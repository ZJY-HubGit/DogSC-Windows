using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DogSC
{
    internal sealed class CameraBeautyPreview : Grid
    {
        readonly MediaElement movie;
        readonly Image processed=new Image{IsHitTestVisible=false,Stretch=Stretch.Fill};
        readonly CameraFaceMask mask=new CameraFaceMask();
        int generation;
        bool busy;
        double lastTime=Double.NaN,lastSmooth=-1,lastWhite=-1;

        internal CameraBeautyPreview(MediaElement media) {
            movie=media;Children.Add(media);Children.Add(processed);ClipToBounds=true;
            media.MediaOpened+=delegate{lastTime=Double.NaN;generation++;};
            Unloaded+=delegate{generation++;processed.Source=null;};
        }
        internal async void UpdateFrame(EffectLayer layer,double time,bool playing) {
            double smooth=layer.CameraSmoothing,white=layer.CameraWhitening;
            if(!CameraBeautyRender.Enabled(layer)) {
                if(lastSmooth>=0){generation++;lastSmooth=lastWhite=-1;lastTime=Double.NaN;processed.Source=null;}
                return;
            }
            if(busy || ActualWidth<2 || ActualHeight<2 || movie.NaturalVideoWidth<1)return;
            if(lastSmooth==smooth && lastWhite==white && Math.Abs(time-lastTime)<(playing?.094:.001))return;
            if(time<lastTime || Math.Abs(time-lastTime)>.35)processed.Source=null;
            lastSmooth=smooth;lastWhite=white;lastTime=time;
            int version=generation;busy=true;
            try {
                double scale=Math.Min(1,320/Math.Max(ActualWidth,ActualHeight));
                int w=Math.Max(2,(int)Math.Round(ActualWidth*scale)),h=Math.Max(2,(int)Math.Round(ActualHeight*scale));
                var vis=new DrawingVisual();
                using(var d=vis.RenderOpen())d.DrawRectangle(new VisualBrush(movie){Stretch=Stretch.Fill},null,new Rect(0,0,w,h));
                var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bmp.Render(vis);
                var pixels=new byte[w*h*4];bmp.CopyPixels(pixels,w*4,0);
                var result=await Task.Run(()=>Process(mask,pixels,w,h,smooth,white,time));
                if(version==generation && IsLoaded)processed.Source=result;
            } catch(InvalidOperationException){processed.Source=null;}
              catch(NotSupportedException){processed.Source=null;}
              catch(System.Runtime.InteropServices.COMException){processed.Source=null;}
            finally {busy=false;}
        }
        static readonly double[] toneLift={0,.075,.1,.055,0};
        static double Tone(double v,double strength){
            // The five tone-curve knots match export. Interpolate the lift for the low-latency preview.
            double p=v/255*4;int i=Math.Min(3,(int)p);
            return Math.Min(255,v+255*strength*(toneLift[i]+(toneLift[i+1]-toneLift[i])*(p-i)));
        }
        static BitmapSource Process(CameraFaceMask tracker,byte[] pixels,int w,int h,double smoothing,double whitening,double time) {
            var gray=new byte[w*h];
            for(int i=0;i<gray.Length;i++){int j=i*4;gray[i]=(byte)((29*pixels[j]+150*pixels[j+1]+77*pixels[j+2]+128)>>8);}
            byte[] face=tracker.Detect(gray,w,h,time);
            if(!Array.Exists(face,p=>p!=0))return null;
            var result=new byte[pixels.Length];
            double sigma=255*(.025+smoothing*.075);var response=new double[256];
            if(smoothing>0)for(int i=0;i<response.Length;i++)response[i]=Math.Exp(-i*i/(2*sigma*sigma));
            for(int j=0;j<face.Length;j++) {
                if(face[j]==0)continue;int k=j*4;
                double a=face[j]/255.0*CameraFaceMask.Skin(pixels[k+2]/255.0,pixels[k+1]/255.0,pixels[k]/255.0);
                if(a<.002)continue;
                int px=j%w,py=j/w;double blue=0,green=0,red=0,mass=0;
                if(smoothing>0){
                    for(int y=Math.Max(0,py-2);y<=Math.Min(h-1,py+2);y++)
                    for(int x=Math.Max(0,px-2);x<=Math.Min(w-1,px+2);x++){
                        int n=y*w+x;double wt=response[Math.Abs(gray[n]-gray[j])]/(1+.3*((x-px)*(x-px)+(y-py)*(y-py)));
                        blue+=pixels[n*4]*wt;green+=pixels[n*4+1]*wt;red+=pixels[n*4+2]*wt;mass+=wt;
                    }
                }
                for(int c=0;c<3;c++) {
                    double value=pixels[k+c];
                    if(mass>0)value+=smoothing*.85*((c==0?blue:c==1?green:red)/mass-value);
                    if(whitening>0)value=Tone(value,whitening);
                    result[k+c]=(byte)Math.Round(a*value);
                }
                result[k+3]=(byte)Math.Round(a*255);
            }
            var output=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,result,w*4);output.Freeze();return output;
        }
    }
}
