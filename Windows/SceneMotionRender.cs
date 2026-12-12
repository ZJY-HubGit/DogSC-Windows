using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Graph=DogSC.EffectsRender.Graph;

namespace DogSC
{
    internal static partial class SceneMotion {
        static string N(double n){return n.ToString("0.######",CultureInfo.InvariantCulture);}
        static double Clip(double x,double lo,double hi){return Math.Max(lo,Math.Min(hi,x));}
        static double Mix(double a,double b,double f){return a+(b-a)*f;}
        static double AngleMix(double a,double b,double f){return a+((b-a+540)%360-180)*f;}
        static double Bezier(double a,double b,double t){return 3*(1-t)*(1-t)*t*a+3*(1-t)*t*t*b+t*t*t;}
        static double Ease(SceneKey k,double p){
            p=Clip(p,0,1);if(p<=0 || p>=1 || k.Easing==SceneEase.线性)return p;
            if(k.Easing==SceneEase.弹簧)return 1-Math.Exp(-7*p)*Math.Cos(9*p);
            double x1=k.Easing==SceneEase.二次方缓动?.45:k.Easing==SceneEase.五次平滑?.82:.65,x2=1-x1,y1=0,y2=1;
            if(k.Easing==SceneEase.自定义曲线){x1=k.X1;x2=k.X2;y1=k.Y1;y2=k.Y2;}
            double lo=0,hi=1;for(int i=0;i<15;i++){double mid=(lo+hi)/2;if(Bezier(x1,x2,mid)<p)lo=mid;else hi=mid;}
            return Bezier(y1,y2,(lo+hi)/2);
        }
        class Phase {
            internal SceneKey A,B;internal double T,Time;
        }
        static Phase At(List<SceneKey> keys,double time){
            int n=keys.FindLastIndex(k=>k.Start<=time);
            if(n<0)return new Phase();
            SceneKey key=keys[n],prev=n>0?keys[n-1]:null;double end=key.Start+key.Duration;
            double enter=Math.Min(key.Duration,key.Enter);
            if(enter>.00001 && time<key.Start+enter){
                if(prev!=null && prev.Return>0 && key.Start>prev.Start+prev.Duration+.034)prev=null;
                return new Phase{A=prev,B=key,T=Ease(key,Mix(key.EnterOffset,1,(time-key.Start)/enter))};
            }
            bool joins=n+1<keys.Count && Math.Abs(end-keys[n+1].Start)<.034;
            if(time<end || joins || key.Return<.00001)return new Phase{A=key,B=key,T=1};
            if(time>=end+key.Return)return new Phase();
            return new Phase{A=key,B=null,T=Ease(key,Mix(key.ReturnOffset,1,(time-end)/key.Return))};
        }

        // Sample only transition intervals. Holds collapse to a single constant, so a
        // long recording needs no per-frame command list or full-resolution mask cache.
        sealed class Table {
            readonly List<double> times=new List<double>();readonly List<double[]> samples=new List<double[]>();
            internal Table(List<SceneKey> keys,double start,double length,Func<Phase,double[]> convert,OpeningTrack opening=null){
                var knots=new SortedSet<double>{start,start+length};
                Action<double> add=t=>{if(t>start && t<start+length)knots.Add(t);};
                if(opening!=null){for(double t=start;t<Math.Min(start+length,opening.End);t+=1.0/30)add(t);add(opening.End);}
                foreach(var k in keys){
                    double end=k.Start+k.Duration,lead=Math.Min(k.Enter,k.Duration);
                    foreach(var edge in new[]{k.Start,k.Start+lead,end,end+k.Return}){
                        add(edge-.00001);add(edge);
                    }
                    foreach(var range in new[]{new[]{k.Start,lead},new[]{end,k.Return}}){
                        int count=Math.Min(64,(int)Math.Ceiling(range[1]*60));
                        for(int i=1;i<count;i++)add(range[0]+range[1]*i/count);
                    }
                }
                foreach(var t in knots){times.Add(t-start);var p=At(keys,t);p.Time=t;samples.Add(convert(p));}
            }
            struct Edge {public double Time,A,Slope;}
            internal string Expr(int column,string time){
                var lines=new List<Edge>();
                for(int i=0;i<times.Count;i++){
                    double a=samples[i][column],slope=i+1<times.Count?(samples[i+1][column]-a)/(times[i+1]-times[i]):0;
                    if(lines.Count>0 && Math.Abs(slope-lines[lines.Count-1].Slope)<.000001 && Math.Abs(a-lines[lines.Count-1].A-lines[lines.Count-1].Slope*(times[i]-lines[lines.Count-1].Time))<.0001)continue;
                    lines.Add(new Edge{Time=times[i],A=a,Slope=slope});
                }
                return Branch(lines,0,lines.Count,time);
            }
            static string Branch(List<Edge> lines,int i,int j,string time){
                if(j-i==1){var e=lines[i];return Math.Abs(e.Slope)<.000001?N(e.A):"("+N(e.A)+"+"+N(e.Slope)+"*("+time+"-"+N(e.Time)+"))";}
                int m=(i+j)/2;return "if(lt("+time+","+N(lines[m].Time)+"),"+Branch(lines,i,m,time)+","+Branch(lines,m,j,time)+")";
            }
        }
        static List<SceneKey> Keys(EffectsSettings s,SceneTrack track){return s.SceneKeys.Where(k=>k.Track==track).OrderBy(k=>k.Start).ThenBy(k=>k.Id).ToList();}
        static readonly SceneKey Flat=new SceneKey{RotationY=0,RotationX=0,RotationZ=0,Scale=1,Perspective=.65};
        static double Center(double focus,double canvas,double content,double scale){
            double recenter=Clip((scale-1)/2,0,1)*.62;
            return Mix(focus*canvas,canvas/2,recenter)+(.5-focus)*content*scale;
        }
        static double[] Corners(Phase phase,int w,int h,int cw,int ch,double baseTilt,bool apron=true,OpeningTrack opening=null){
            var a=phase.A??Flat;var b=phase.B??Flat;double f=phase.T,scale=Math.Max(.01,Mix(a.Scale,b.Scale,f));
            double x=Mix(Center(a.X,w,cw,a.Scale),Center(b.X,w,cw,b.Scale),f),y=Mix(Center(a.Y,h,ch,a.Scale),Center(b.Y,h,ch,b.Scale),f);
            var op=opening==null?OpeningPose.Flat:opening.At(phase.Time,w,h);scale*=op.Scale;x+=op.X;y+=op.Y;
            double fx=phase.A==null?b.X:phase.B==null?a.X:Mix(a.X,b.X,f),fy=phase.A==null?b.Y:phase.B==null?a.Y:Mix(a.Y,b.Y,f);
            double px=x+(fx-.5)*cw*scale,py=y+(fy-.5)*ch*scale;
            double rx=Clip(AngleMix(a.RotationX,b.RotationX,f)+op.Rx,-89,89)*Math.PI/180,ry=Clip(AngleMix(a.RotationY,b.RotationY,f)+baseTilt+op.Ry,-89,89)*Math.PI/180,rz=AngleMix(a.RotationZ,b.RotationZ,f)*Math.PI/180;
            double perspective=Clip(Mix(a.Perspective,b.Perspective,f)+op.Perspective,0,2);
            double distance=Math.Max(cw,ch)*scale*2/Math.Max(.000001,perspective);
            var result=new double[8];for(int n=0;n<4;n++){
                // Two transparent pixels outside every edge prevent the filter's
                // edge-clamp sampling from smearing the decorated card into the background.
                double edgeX=apron?w/2.0+2:cw/2.0,edgeY=apron?h/2.0+2:ch/2.0;
                double u=x+((n&1)==0?-edgeX:edgeX)*scale-px,v=y+(n<2?-edgeY:edgeY)*scale-py;
                double xx=u*Math.Cos(ry)+v*Math.Sin(rx)*Math.Sin(ry), yy=v*Math.Cos(rx);
                double z=-u*Math.Sin(ry)+v*Math.Sin(rx)*Math.Cos(ry),p=distance/Math.Max(.12*distance,distance-z);
                result[2*n]=(apron?2:0)+px+p*(xx*Math.Cos(rz)-yy*Math.Sin(rz));result[2*n+1]=(apron?2:0)+py+p*(xx*Math.Sin(rz)+yy*Math.Cos(rz));
            }return result;
        }
        internal static double[] PreviewCorners(EffectsSettings s,double t,int w,int h,int cw,int ch){
            var phase=At(Keys(s,SceneTrack.屏幕),t);phase.Time=t;return Corners(phase,w,h,cw,ch,s.Tilt,false,OpeningSequence.Track(s,"屏幕"));
        }
        internal static double[] PreviewCamera(EffectsSettings s,double t,EffectLayer l,int w,int h,double aspect){
            var p=At(Keys(s,SceneTrack.摄像头),t);var a=CameraRect(p.A,l,w,h,aspect);var b=CameraRect(p.B,l,w,h,aspect);
            for(int i=0;i<a.Length;i++)a[i]=Mix(a[i],b[i],p.T);
            var opening=OpeningSequence.Track(s,"摄像头");if(opening!=null)opening.At(t,w,h).Rect(a);return a;
        }
        static string Project(Graph g,string video,Table table,string rate,int firstColumn){
            string time="(in/("+rate+"))";
            var filters=new List<string>();for(int i=0;i<4;i++){
                filters.Add("x"+i+"='"+table.Expr(firstColumn+i*2,time)+"'");filters.Add("y"+i+"='"+table.Expr(firstColumn+i*2+1,time)+"'");
            }
            return g.Node(video+"perspective=sense=destination:eval=frame:"+String.Join(":",filters));
        }
        static string Still(Graph g,string path,string rate,string format){
            return g.Node("["+g.AddInput(path,true,rate)+":v]loop=loop=-1:size=1:start=0,setpts=N/("+rate+"*TB),format="+format);
        }
        internal static string Screen(Graph g,string dir,string video,int w,int h,int cw,int ch,string rate,double duration,EffectsSettings s,string bg,string decoration){
            var keys=Keys(s,SceneTrack.屏幕);
            video=Focus(g,dir,video,cw,ch,rate,duration,keys);
            video=g.Node(video+"scale="+cw+":"+ch+",setsar=1,format=yuva444p");
            video=g.Masked(dir,video,cw,ch,s.Radius,rate);
            string chrome=Still(g,decoration,rate,"yuva444p");
            string card=g.Node(chrome+video+"overlay=x=(W-w)/2:y=(H-h)/2:format=auto:shortest=1,format=yuva444p,pad=iw+4:ih+4:2:2:color=black@0");
            var opening=OpeningSequence.Track(s,"屏幕");var table=new Table(keys,0,duration,p=>Corners(p,w,h,cw,ch,s.Tilt,true,opening),opening);
            card=Project(g,card,table,rate,0);
            card=g.Node(card+"crop="+w+":"+h+":2:2");
            if(opening!=null)card=opening.Opacity(g,card,w,h,rate,0);
            return g.Node(bg+card+"overlay=shortest=1:format=auto,format=yuv420p");
        }

        static string Focus(Graph g,string dir,string video,int w,int h,string rate,double duration,List<SceneKey> keys){
            for(int i=0;i<keys.Count;i++){
                var key=keys[i];if(key.Focus==SceneFocus.关闭 || (key.Blur==0 && key.Dimming==0) || key.Start>=duration)continue;
                double next=i+1<keys.Count?keys[i+1].Start:duration;
                double end=Math.Min(next,key.Return>0?key.Start+key.Duration+key.Return:duration);
                if(end<=key.Start)continue;
                int mw=Math.Max(16,(int)Math.Round(320.0*w/Math.Max(w,h))),mh=Math.Max(16,(int)Math.Round(320.0*h/Math.Max(w,h)));
                string path=Path.Combine(dir,"focus-"+i+".png");double rad=key.Angle*Math.PI/180;
                using(var bitmap=new Bitmap(mw,mh,PixelFormat.Format24bppRgb)){
                    var data=bitmap.LockBits(new Rectangle(0,0,mw,mh),ImageLockMode.WriteOnly,PixelFormat.Format24bppRgb);
                    try{byte[] buffer=new byte[data.Stride*mh];
                    double centerX=key.FocusFollowsAnchor?key.X:key.FocusX,centerY=key.FocusFollowsAnchor?key.Y:key.FocusY;
                    for(int y=0;y<mh;y++)for(int x=0;x<mw;x++){
                        double dx=(x+.5)/mw*w-centerX*w,dy=(y+.5)/mh*h-centerY*h;
                        double distance=key.Focus==SceneFocus.径向?Math.Sqrt(dx*dx+dy*dy):Math.Abs(-dx*Math.Sin(rad)+dy*Math.Cos(rad));
                        double a=Clip((distance-Math.Min(w,h)*key.FocusSize/2)/Math.Max(1,Math.Min(w,h)*key.Softness*.4),0,1);
                        byte value=(byte)Math.Round(255*a*a*(3-2*a));int at=y*data.Stride+x*3;buffer[at]=buffer[at+1]=buffer[at+2]=value;
                    }Marshal.Copy(buffer,0,data.Scan0,buffer.Length);}finally{bitmap.UnlockBits(data);} bitmap.Save(path,ImageFormat.Png);
                }
                string clear="focusC"+i,blur="focusB"+i;g.Nodes.Add(video+"split["+clear+"]["+blur+"]");
                string v=g.Node("["+blur+"]"+(key.Blur>0?"gblur=sigma="+N(Math.Max(.01,key.Blur*28*Math.Min(w,h)/1080.0))+",":"")+
                    "lutyuv=y='16+(val-16)*"+N(1-key.Dimming)+"',format=yuv444p");
                string mask=Still(g,path,rate,"gray");
                // The focus mask and blurred picture share the fitted card geometry.
                mask=g.Node(mask+"scale="+w+":"+h+",format=gray"+(key.Enter>.00001?",fade=t=in:st="+N(key.Start)+":d="+N(Math.Min(key.Enter,key.Duration)):"")+
                    (key.Return>.00001?",fade=t=out:st="+N(key.Start+key.Duration)+":d="+N(key.Return):""));
                v=g.Node(v+"scale="+w+":"+h);v=g.Node(v+mask+"alphamerge");
                video=g.Node("["+clear+"]scale="+w+":"+h);video=g.Node(video+v+"overlay=enable='between(t,"+N(key.Start)+","+N(end)+")':shortest=1");
            }
            return video;
        }

        static double[] CameraRect(SceneKey key,EffectLayer layer,int w,int h,double aspect){
            CameraPose p=key==null?layer.CameraBase:key.Camera;
            if(p==null){double width=w*layer.Width/100,height=width/aspect;
                return layer.Fill?new[]{0.0,0,w,(double)h,0,1}:new[]{w*layer.X/100-width/2,h*layer.Y/100-height/2,width,height,(double)layer.Radius,1};}
            if(p.Shape==CameraFrame.全屏)return new[]{0.0,0,w,(double)h,0,p.Opacity};
            double ar=p.Shape==CameraFrame.原始?aspect:p.Shape==CameraFrame.横向?1.5:p.Shape==CameraFrame.纵向?.72:1;
            double height2=Math.Min(Math.Min(w,h)*1.2,Math.Max(Math.Min(w,h)/15.0,p.Size*Math.Min(w,h))),width2=ar*height2;
            double fit=Math.Min(1,Math.Min(1.2*w/width2,1.2*h/height2));width2*=fit;height2*=fit;
            double ix=Clip(Math.Min(w,h)*.018,0,Math.Max(0,w-width2)/2),iy=Clip(Math.Min(w,h)*.018,0,Math.Max(0,h-height2)/2);
            return new[]{ix+p.X*(w-width2-2*ix),iy+p.Y*(h-height2-2*iy),width2,height2,
                .5*Math.Min(width2,height2)*(p.Shape==CameraFrame.圆形?1:p.Roundness),p.Opacity};
        }
        static string CameraMask(Graph g,string dir,List<SceneKey> keys,EffectLayer layer,int w,int h,double aspect,string rate,double seconds,double fps,Action<string> progress,OpeningTrack opening){
            int mw=Math.Min(480,w),mh=Math.Max(4,(int)Math.Round((double)mw*h/w));float sx=mw/(float)w,sy=mh/(float)h;
            string stem="camera-mask-"+g.InputCount+"-",manifest=Path.Combine(dir,stem+"sequence.ffconcat");
            int count=Math.Max(1,(int)Math.Ceiling(seconds*fps-1e-6)),held=0,images=0;
            string previous=null;double[] last=null;
            using(var list=new StreamWriter(manifest,false,new System.Text.UTF8Encoding(false))){
                list.WriteLine("ffconcat version 1.0");
                Action<string,int> write=(name,n)=>{list.WriteLine("file '"+name+"'");list.WriteLine("option framerate "+rate);list.WriteLine("duration "+N(n/fps));};
                for(int i=0;i<count;i++){
                    if(i%120==0 && progress!=null)progress("正在生成摄像头运动蒙版");
                    var p=At(keys,layer.Start+i/fps);
                    var a=CameraRect(p.A,layer,w,h,aspect);var b=CameraRect(p.B,layer,w,h,aspect);
                    for(int j=0;j<a.Length;j++)a[j]=Mix(a[j],b[j],p.T);
                    if(opening!=null)opening.At(layer.Start+i/fps,w,h).Rect(a);
                    bool same=last!=null;
                    if(same)for(int j=0;j<a.Length;j++)if(Math.Abs(last[j]-a[j])>(j==5?.001:.04)){same=false;break;}
                    if(same){held++;continue;}
                    if(previous!=null)write(previous,held);
                    string name=stem+(images++)+".png";
                    using(var bmp=new Bitmap(mw,mh,PixelFormat.Format24bppRgb))
                    using(var draw=Graphics.FromImage(bmp))
                    using(var shape=new System.Drawing.Drawing2D.GraphicsPath()){
                        draw.Clear(Color.Black);draw.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        float x=(float)a[0]*sx,y=(float)a[1]*sy,rw=(float)a[2]*sx,rh=(float)a[3]*sy;
                        float rx=Math.Max(0,Math.Min(rw,(float)(a[4]*2)*sx)),ry=Math.Max(0,Math.Min(rh,(float)(a[4]*2)*sy));
                        if(rx<.5f || ry<.5f)shape.AddRectangle(new RectangleF(x,y,rw,rh));else{
                            shape.AddArc(x,y,rx,ry,180,90);shape.AddArc(x+rw-rx,y,rx,ry,270,90);
                            shape.AddArc(x+rw-rx,y+rh-ry,rx,ry,0,90);shape.AddArc(x,y+rh-ry,rx,ry,90,90);shape.CloseFigure();
                        }
                        int opacity=(int)Math.Round(255*Clip(a[5],0,1));
                        using(var brush=new SolidBrush(Color.FromArgb(opacity,opacity,opacity)))draw.FillPath(brush,shape);
                        bmp.Save(Path.Combine(dir,name),ImageFormat.Png);
                    }
                    previous=name;last=a;held=1;
                }
                write(previous,held);
                // FFconcat assigns a duration to a still using the next packet's PTS.
                list.WriteLine("file '"+previous+"'");list.WriteLine("option framerate "+rate);
            }
            string index=(g.InputCount++).ToString(CultureInfo.InvariantCulture);
            g.Args.AddRange(new[]{"-f","concat","-safe","0","-i",Path.GetFileName(manifest)});
            return g.Node("["+index+":v]fps="+rate+",trim=duration="+N(seconds)+",scale="+w+":"+h+",format=gray");
        }
        internal static string Camera(Graph g,string video,string id,int sw,int sh,int w,int h,string rate,double seconds,EffectLayer l,EffectsSettings settings,string dir,double fps,Action<string> progress){
            var curves=Keys(settings,SceneTrack.摄像头);double aspect=sw/(double)sh;var opening=OpeningSequence.Track(settings,"摄像头");
            var table=new Table(curves,l.Start,seconds,delegate(Phase p){
                var a=CameraRect(p.A,l,w,h,aspect);var b=CameraRect(p.B,l,w,h,aspect);
                var r=new double[14];for(int i=0;i<6;i++)r[i]=Mix(a[i],b[i],p.T);
                if(opening!=null)opening.At(p.Time,w,h).Rect(r);
                double tw=Math.Max(r[2],aspect*r[3]),th=tw/aspect,left=r[0]+(r[2]-tw)/2,top=r[1]+(r[3]-th)/2;
                for(int n=0;n<4;n++){r[6+n*2]=left+((n&1)==0?0:tw);r[7+n*2]=top+(n<2?0:th);}return r;
            },opening);
            string content=g.Node("["+id+":v]trim=start="+N(l.SourceStart)+":duration="+N(seconds*l.Rate)+",setpts=(PTS-STARTPTS)/"+N(l.Rate)+",fps="+rate);
            content=CameraBeautyRender.Apply(g,content,dir,l,sw,sh,seconds,rate,progress);
            content=g.Node(content+"scale="+w+":"+h+",setsar=1,format=yuv444p");
            content=Project(g,content,table,rate,6);
            string mask=CameraMask(g,dir,curves,l,w,h,aspect,rate,seconds,fps,progress,opening);
            content=g.Node(content+mask+"alphamerge");
            if(l.Fade>0){double d=Math.Min(l.Fade,seconds/2);content=g.Node(content+"fade=t=in:st=0:d="+N(d)+":alpha=1,fade=t=out:st="+N(seconds-d)+":d="+N(d)+":alpha=1");}
            content=g.Node(content+"setpts=PTS+"+N(l.Start)+"/TB");return g.Node(video+content+"overlay=eof_action=pass:repeatlast=0:enable='gte(t,"+N(l.Start)+")'");
        }
    }
}



