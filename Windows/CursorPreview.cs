using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace DogSC
{
    internal sealed class CursorPreview : FrameworkElement
    {
        struct Sample{public double Time,X,Y,Moved,Click,ClickX,ClickY;public CursorShape Shape;}
        sealed class Trace{public Sample[] Points;}
        readonly Dictionary<CursorShape,Geometry> shapes=new Dictionary<CursorShape,Geometry>();
        string file;Trace trace;CancellationTokenSource loading;
        EffectsSettings fx;double at,unit;
        static Trace Read(string path,CancellationToken token){
            var points=new List<Sample>();Sample previous=new Sample{Time=-1,Click=Double.NegativeInfinity};bool down=false;
            foreach(var row in CursorMotion.Samples(path)){
                token.ThrowIfCancellationRequested();double t,x,y;
                if(row.Length<4 || !Double.TryParse(row[0],NumberStyles.Float,CultureInfo.InvariantCulture,out t) || !Double.TryParse(row[1],NumberStyles.Float,CultureInfo.InvariantCulture,out x) || !Double.TryParse(row[2],NumberStyles.Float,CultureInfo.InvariantCulture,out y) || !(t>=previous.Time && x>=0 && x<=1 && y>=0 && y<=1))continue;
                bool pressed=row[3]=="1"||row[3].Equals("true",StringComparison.OrdinalIgnoreCase);
                if(previous.Time<0 || Math.Abs(x-previous.X)+Math.Abs(y-previous.Y)>.0005 || pressed!=down)previous.Moved=t;
                if(pressed&&!down){previous.Click=t;previous.ClickX=x;previous.ClickY=y;}
                down=pressed;previous.Time=t;previous.X=x;previous.Y=y;previous.Shape=CursorArtwork.FromAsset(row.Length>4?row[4]:"");points.Add(previous);
            }return new Trace{Points=points.ToArray()};
        }
        async void Load(string path){
            if(loading!=null)loading.Cancel();file=path;trace=null;
            if(path==null)return;
            var job=new CancellationTokenSource();loading=job;
            try{var result=await Task.Run(()=>Read(path,job.Token)).ConfigureAwait(false);
                await Dispatcher.InvokeAsync((Action)delegate{if(file==path&&!job.IsCancellationRequested){trace=result;InvalidateVisual();}});
            }catch(OperationCanceledException){}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
            await Dispatcher.InvokeAsync((Action)delegate{if(loading==job)loading=null;job.Dispose();});
        }
        internal void Reset(){Load(null);}
        internal void At(EditorClip clip,EffectsSettings s,double time,double relativeScale){
            string next=clip==null||s==null||(!s.ClickFeedback&&(s.PointerShape==CursorShape.原始录像||s.PointerShape==CursorShape.隐藏))?null:clip.PointerFile;
            if(String.IsNullOrEmpty(next) && clip!=null&&s!=null && (s.ClickFeedback||(s.PointerShape!=CursorShape.原始录像&&s.PointerShape!=CursorShape.隐藏))){
                next=Path.ChangeExtension(clip.File,".cursor.csv");if(!File.Exists(next))next=null;
            }
            if(file!=next)Load(next);at=time;unit=relativeScale;fx=s;InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc){
            if(fx==null||trace==null||trace.Points.Length==0 || ActualWidth<=0 || ActualHeight<=0)return;
            var points=trace.Points;int lo=0,hi=points.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(points[mid].Time<=at)lo=mid+1;else hi=mid;}
            if(lo==0)return;var p=points[lo-1];
            if(fx.ClickFeedback){double dt=at-p.Click,phase=dt/CursorArtwork.Duration(fx.PointerClickStyle);
                if(phase>=0&&phase<1){
                    var color=CursorArtwork.ColorOf(fx);var brush=new SolidColorBrush(Color.FromRgb(color.R,color.G,color.B));
                    var center=new Point(p.ClickX*ActualWidth,p.ClickY*ActualHeight);
                    double r=Math.Max(1,.023*unit*fx.PointerClickScale*(.35+.85*phase));var pen=new Pen(brush,Math.Max(1,unit*.002));
                    dc.PushOpacity(Math.Min(1,Math.Max(.05,fx.PointerClickOpacity))*(1-phase));
                    if(fx.PointerClickStyle==PointerClick.聚焦微闪){
                        var shape=new StreamGeometry();using(var ctx=shape.Open()){
                            ctx.BeginFigure(new Point(center.X,center.Y-r),true,true);
                            for(int i=1;i<8;i++){double angle=-Math.PI/2+i*Math.PI/4;double k=i%2==0?r:r*.27;
                                ctx.LineTo(new Point(center.X+Math.Cos(angle)*k,center.Y+Math.Sin(angle)*k),true,false);}
                        }dc.DrawGeometry(brush,null,shape);
                    }else {dc.DrawEllipse(fx.PointerClickStyle==PointerClick.柔和光晕?brush:null,pen,center,r,r);
                        if(fx.PointerClickStyle==PointerClick.弹性双环)dc.DrawEllipse(null,pen,center,r*.65,r*.65);}
                    dc.Pop();
                }
            }
            CursorShape kind=fx.PointerShape==CursorShape.自动?p.Shape:fx.PointerShape;
            if(kind==CursorShape.原始录像||kind==CursorShape.隐藏 || (fx.PointerIdle>0&&at-p.Moved>fx.PointerIdle))return;
            double kx=p.X,ky=p.Y;if(lo<points.Length){var n=points[lo];double u=Math.Max(0,Math.Min(1,(at-p.Time)/Math.Max(.0001,n.Time-p.Time)));kx+=(n.X-kx)*u;ky+=(n.Y-ky)*u;}
            Geometry glyph;if(!shapes.TryGetValue(kind,out glyph)){glyph=Geometry.Parse(CursorArtwork.Path(kind).Replace("m ","M ").Replace("l ","L ").Replace("b ","C ")+" Z");glyph.Freeze();shapes.Add(kind,glyph);}
            double scale=Math.Max(.25,unit*.001*(fx.PointerSize>0?fx.PointerSize:1));bool black=kind==CursorShape.黑色箭头;
            dc.PushTransform(new TranslateTransform(kx*ActualWidth,ky*ActualHeight));dc.PushTransform(new ScaleTransform(scale,scale));
            dc.DrawGeometry(black?Brushes.Black:Brushes.White,new Pen(black?Brushes.White:Brushes.Black,1.2),glyph);dc.Pop();dc.Pop();
        }
    }
}
