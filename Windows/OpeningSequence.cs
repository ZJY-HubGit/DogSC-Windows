using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    public partial class EffectsSettings
    {
        [Browsable(false)] public OpeningSequence Opening {get;set;}
    }
    public class OpeningSequence
    {
        internal static readonly string[] Roles={"屏幕","摄像头","贴图"},Presets={"聚拢","侧滑","轻 3D"},Curves={"smooth","swift","gentle"};
        public bool Enabled;
        public string Preset="轻 3D",Curve="swift";
        public double Duration=2.2,Stagger=.16;
        public string[] Included=(string[])Roles.Clone(),Order=(string[])Roles.Clone();
        internal OpeningSequence Copy(){var o=(OpeningSequence)MemberwiseClone();o.Included=Included.ToArray();o.Order=Order.ToArray();return o;}
        static double Clamp(double n,double lo,double hi,double fallback){return Double.IsNaN(n)||Double.IsInfinity(n)?fallback:Math.Min(hi,Math.Max(lo,n));}
        internal double MaxStagger {get{return Included.Length<=1?1.2:Math.Min(1.2,(Duration-.18)/(Included.Length-1));}}
        internal void Normalize()
        {
            Duration=Clamp(Duration,.4,8,2.2);Included=(Included??Roles).Where(Roles.Contains).Distinct().ToArray();
            Order=(Order??Roles).Concat(Roles).Where(Roles.Contains).Distinct().ToArray();Stagger=Clamp(Stagger,0,MaxStagger,.16);
            if(!Presets.Contains(Preset))Preset="轻 3D";if(!Curves.Contains(Curve))Curve="swift";
        }
        internal static OpeningSequence Import(Map map)
        {
            if(map==null)return null;
            var s=new OpeningSequence{Enabled=map.Flag("isEnabled"),Preset=map.Str("preset","轻 3D"),Curve=map.Str("motionCurve","swift"),
                Duration=map.Num("duration",2.2),Stagger=map.Num("stagger",.16)};
            var include=map.Get("includedElements") as object[];if(include!=null)s.Included=include.OfType<string>().ToArray();
            var order=map.Get("elementOrder") as object[];if(order!=null)s.Order=order.OfType<string>().ToArray();
            s.Normalize();return s;
        }
        internal static OpeningTrack Track(EffectsSettings settings,string role)
        {
            var seq=settings.Opening;if(seq==null || !seq.Enabled || !seq.Included.Contains(role))return null;
            bool camera=settings.Layers.Exists(l=>l.IsCamera&&l.Start<.0001),sticker=settings.Layers.Exists(l=>l.Type=="Image"&&l.Start<.0001);
            var roster=seq.Order.Where(r=>seq.Included.Contains(r)&&(r=="屏幕"||r=="摄像头"&&camera||r=="贴图"&&sticker)).ToArray();
            int i=Array.IndexOf(roster,role);if(i<0)return null;
            double stagger=Math.Min(seq.Stagger,roster.Length<=1?1.2:Math.Min(1.2,(seq.Duration-.18)/(roster.Length-1)));
            return new OpeningTrack(seq,role,i*stagger,Math.Max(.18,seq.Duration-stagger*(roster.Length-1)));
        }
    }
    internal struct OpeningPose
    {
        internal double Scale,X,Y,Alpha,Rx,Ry,Perspective;
        internal static readonly OpeningPose Flat=new OpeningPose{Scale=1,Alpha=1};
        internal void Rect(double[] box){box[0]+=box[2]*(1-Scale)*.5+X;box[1]+=box[3]*(1-Scale)*.5+Y;box[2]*=Scale;box[3]*=Scale;box[4]*=Scale;box[5]*=Alpha;}
    }
    internal sealed class OpeningTrack
    {
        readonly OpeningSequence spec;readonly double delay,length,scale,x,y;readonly bool rotate;
        internal double End {get{return delay+length;}}
        internal OpeningTrack(OpeningSequence s,string role,double start,double duration){
            spec=s;delay=start;length=duration;bool screen=role=="屏幕",camera=role=="摄像头";
            if(s.Preset=="聚拢"){scale=screen?.72:camera?.58:.62;x=screen?-1.05:camera?1.12:-1.30;y=screen?-.62:camera?.72:-.70;}
            else if(s.Preset=="侧滑"){scale=screen?.94:camera?.88:.9;x=screen?-1.12:camera?1.15:-1.35;y=0;}
            else {scale=screen?.80:camera?.72:.76;x=screen?-1.05:camera?1.10:-1.30;y=screen?.08:camera?.16:-.12;rotate=screen;}
        }
        double Ease(double f){return spec.Curve=="smooth"?f*f*f*(f*(f*6-15)+10):1-Math.Pow(1-f,spec.Curve=="gentle"?3:4);}
        internal OpeningPose At(double t,int w,int h)
        {
            if(t>=End)return OpeningPose.Flat;
            double f=Math.Max(0,Math.Min(1,(t-delay)/length)),e=Ease(f),r=rotate?Math.Pow(1-f,1.5):0;
            double settled=Math.Max(0,Math.Min(1.04,1+1.35*Math.Pow(f-1,3)+.35*Math.Pow(f-1,2)));
            return new OpeningPose{Scale=scale+(settled-scale)*e,X=x*w*(1-e),Y=y*h*(1-e),Alpha=Ease(Math.Min(f*1.65,1)),Rx=9*r,Ry=-22*r,Perspective=.72*r};
        }
        static string N(double n){return n.ToString("0.######",CultureInfo.InvariantCulture);}
        string Fraction(string t){return "clip(("+t+"-"+N(delay)+")/"+N(length)+",0,1)";}
        string EaseExpr(string f){return spec.Curve=="smooth"?"(pow("+f+",3)*("+f+"*("+f+"*6-15)+10))":"(1-pow(1-"+f+","+(spec.Curve=="gentle"?3:4)+"))";}
        internal string Offset(bool horizontal,string time){return N(horizontal?x:y)+"*(1-"+EaseExpr(Fraction(time))+")";}
        internal string ScaleExpr(string t){
            string f=Fraction(t),settled="clip(1+1.35*pow("+f+"-1,3)+.35*pow("+f+"-1,2),0,1.04)";
            return "("+N(scale)+"+("+settled+"-"+N(scale)+")*"+EaseExpr(f)+")";
        }
        internal string Opacity(EffectsRender.Graph g,string item,int w,int h,string rate,double start)
        {
            string mask=g.Node("nullsrc=s=2x2:r="+rate+",format=gray,geq=lum='255*"+EaseExpr("min(1,1.65*"+Fraction("(T+"+N(start)+")")+")")+"',scale="+w+":"+h);
            string rgb="openingRGB"+g.Nodes.Count,original="openingOriginal"+g.Nodes.Count;g.Nodes.Add(item+"split["+rgb+"]["+original+"]");
            string alpha=g.Node("["+original+"]alphaextract");alpha=g.Node(alpha+mask+"blend=all_mode=multiply:shortest=1");
            return g.Node("["+rgb+"]"+alpha+"alphamerge");
        }
    }
}
