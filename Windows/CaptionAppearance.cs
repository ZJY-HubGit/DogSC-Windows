using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    public partial class EffectsSettings
    {
        [Browsable(false)] public CaptionAppearance SubtitleStyle {get;set;}
    }
    public class CaptionAppearance
    {
        public double FontScale=.03,BottomMargin=.05,BackgroundOpacity=1;
        public string TextColor="#FFFFFF",FontDesign="system",FontFamily="",Entrance="none";
        public bool Bold=true,ShowsSecondary=true;
        internal static readonly string[] Modes={"none","fade","rise","pop","typewriter"}, ModeLabels={"无","淡入","上浮","弹出","打字"};
        internal static readonly string[] Fonts={"system","rounded","serif","mono"},FontLabels={"默认","圆体","衬线","等宽"};
        internal static CaptionAppearance FromMac(Map m)
        {
            return new CaptionAppearance{FontScale=m.Num("fontScale",.03),BottomMargin=m.Num("bottomMargin",.05),BackgroundOpacity=m.Num("backgroundOpacity",1),
                TextColor=m.Str("textColor","#FFFFFF"),FontFamily=m.Str("fontFamily"),FontDesign=m.Str("font","system"),Entrance=m.Str("entrance","none"),
                Bold=m.Get("bold")==null||m.Flag("bold"),ShowsSecondary=m.Get("showsSecondary")==null||m.Flag("showsSecondary")};
        }
        internal static CaptionAppearance Read(EffectsSettings s)
        {
            return s.SubtitleStyle??new CaptionAppearance{FontScale=s.SubtitleSize/288.0,BackgroundOpacity=0,FontFamily=s.SubtitleFont,Entrance=s.SubtitleFade?"fade":"none"};
        }
        internal static CaptionAppearance Edit(EffectsSettings s){return s.SubtitleStyle??(s.SubtitleStyle=Read(s));}
        internal string Family { get {
            if(!String.IsNullOrWhiteSpace(FontFamily))return FontFamily;
            return FontDesign=="serif"?"SimSun":FontDesign=="mono"?"Consolas":FontDesign=="rounded"?"Arial Rounded MT Bold":"Microsoft YaHei UI";
        } }
        internal Color ColorValue {get {
            string hex=(TextColor??"").Trim().TrimStart('#');uint rgb;
            if(hex.Length!=6 || !UInt32.TryParse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out rgb))return Colors.White;
            return Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
        }}
    }
    internal sealed class CaptionLayout
    {
        static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        readonly CaptionAppearance style;
        readonly string[] lines;
        readonly FormattedText[] formatted;
        readonly double[] centerY,sizes;
        readonly int[] stops;
        readonly double w,h,bw,bh,y,r;
        readonly Typeface typeface;
        readonly Brush ink;
        static double Limit(double n,double low=0,double high=1){return Math.Max(low,Math.Min(high,n));}
        static string N(double n){return n.ToString("0.###",Invariant);}
        static string Stamp(double t){long n=(long)Math.Round(t*100);return String.Format(Invariant,"{0}:{1:00}:{2:00}.{3:00}",n/360000,n/6000%60,n/100%60,n%100);}
        FormattedText Run(string text,double pts){return new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,typeface,pts,ink,1.0);}
        internal CaptionLayout(CaptionAppearance s,string text,double width,double height,bool top)
        {
            style=s;w=width;h=height;string input=(text??"").Replace("\r","");var split=input.Split('\n');
            lines=s.ShowsSecondary&&split.Length>1?new[]{split[0],String.Join(" ",split.Skip(1)).Trim()}:new[]{split[0]};
            if(lines.Length>1 && lines[1].Length==0)lines=new[]{lines[0]};
            stops=StringInfo.ParseCombiningCharacters(lines[0]);ink=new SolidColorBrush(s.ColorValue);
            typeface=new Typeface(new FontFamily(s.Family),FontStyles.Normal,s.Bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal);
            double fs=Math.Max(8,h*Limit(s.FontScale,.001,.7));r=fs*.3;double pad=fs*.45,maxLine=0;
            formatted=new FormattedText[lines.Length];centerY=new double[lines.Length];sizes=new double[lines.Length];double lineY=pad*.55;
            for(int i=0;i<lines.Length;i++){
                double size=fs*(i==0?1:.72);var run=Run(lines[i],size);
                if(run.Width>w*.9){size=Math.Max(.1,size*w*.9/run.Width);run=Run(lines[i],size);}
                sizes[i]=size;formatted[i]=run;maxLine=Math.Max(maxLine,run.Width);
                lineY+=i==0?0:fs*.12;double lineHeight=size*(i==0?1.25:1.3);centerY[i]=lineY+lineHeight*.5;lineY+=lineHeight;
            }
            bw=Math.Ceiling(maxLine+2*pad);bh=Math.Ceiling(lineY+pad*.55);double margin=h*Limit(s.BottomMargin,0,.95);
            y=top?margin:h-margin-bh;
        }
        internal struct Pose{
            public double Alpha,Scale,Offset;public int Visible;
            internal bool Same(Pose other){return Alpha==other.Alpha && Scale==other.Scale && Offset==other.Offset && Visible==other.Visible;}
        }
        internal Pose At(double elapsed,double remaining)
        {
            double enter=Limit(elapsed/.28),exit=Limit(remaining/.28),ease=1-Math.Pow(1-Math.Min(enter,exit),3);
            var p=new Pose{Alpha=1,Scale=1,Visible=stops.Length};string mode=style.Entrance;
            if(mode=="fade" || mode=="rise" || mode=="pop")p.Alpha=ease;
            if(mode=="rise")p.Offset=(1-ease)*bh*.35;
            if(mode=="pop")p.Scale=.86+.14*ease;
            if(mode=="typewriter"){p.Alpha=exit;p.Visible=(int)(stops.Length*Limit((elapsed+1e-8)/Math.Max(.01,Math.Min(1.2,stops.Length*.045))));}
            return p;
        }
        internal void Draw(DrawingContext graphics,Pose p)
        {
            if(p.Alpha<=0)return;
            double center=w*.5;graphics.PushOpacity(p.Alpha);graphics.PushTransform(new TranslateTransform(0,p.Offset));
            graphics.PushTransform(new ScaleTransform(p.Scale,p.Scale,center,y+bh*.5));
            if(style.BackgroundOpacity>.001)graphics.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)Math.Round(255*Limit(style.BackgroundOpacity)),0,0,0)),null,
                new Rect(center-bw*.5,y,bw,bh),r,r);
            for(int i=0;i<lines.Length;i++){
                var run=formatted[i];double x=center-run.Width*.5;var shown=run;
                if(i==0&&p.Visible<stops.Length)shown=Run(lines[0].Substring(0,stops[p.Visible]),sizes[i]);
                graphics.DrawText(shown,new Point(x,y+centerY[i]-run.Height*.5));
            }
            graphics.Pop();graphics.Pop();graphics.Pop();
        }
        static string AssText(string text){return text.Replace("\\","\\\u200b").Replace("{","｛").Replace("}","｝");}
        static string Alpha(double a){return "&H"+((int)Math.Round(255*(1-Limit(a)))).ToString("X2")+"&";}
        static void Event(StringBuilder ass,int layer,double start,double end,string tags,string content){
            if(Stamp(start)==Stamp(end))return;
            ass.Append("Dialogue: ").Append(layer).Append(',').Append(Stamp(start)).Append(',').Append(Stamp(end)).Append(",Main,,0,0,0,,{").Append(tags).Append('}').AppendLine(content);
        }
        static string RoundBox(double x,double y,double radius){
            double r=Math.Min(radius,Math.Min(x,y)/2),k=r*.448;
            return "m "+N(r)+" 0 l "+N(x-r)+" 0 b "+N(x-k)+" 0 "+N(x)+" "+N(k)+" "+N(x)+" "+N(r)+" l "+N(x)+" "+N(y-r)+
                " b "+N(x)+" "+N(y-k)+" "+N(x-k)+" "+N(y)+" "+N(x-r)+" "+N(y)+" l "+N(r)+" "+N(y)+" b "+N(k)+" "+N(y)+" 0 "+N(y-k)+" 0 "+N(y-r)+
                " l 0 "+N(r)+" b 0 "+N(k)+" "+N(k)+" 0 "+N(r)+" 0";
        }
        internal void AppendAss(StringBuilder ass,double start,double end,double fps)
        {
            // Hold intervals are single ASS events. Only entrance, exit and typing need sampled poses.
            double duration=end-start,into=style.Entrance=="none"?0:style.Entrance=="typewriter"?Math.Min(1.2,stops.Length*.045):.28;
            end=Math.Max(start,end);double outTime=style.Entrance=="none"?0:.28;
            var boundaries=new SortedSet<double>{start,end};
            double step=1/Limit(fps,1,100);
            for(double t=start+step;t<Math.Min(end,start+into);t+=step)boundaries.Add(t);
            if(start+into<end)boundaries.Add(start+into);
            if(end-outTime>start)boundaries.Add(end-outTime);
            for(double t=Math.Max(start,end-outTime)+step;t<end;t+=step)boundaries.Add(t);
            var points=boundaries.ToArray();Color c=style.ColorValue;string rgb="&H"+c.B.ToString("X2")+c.G.ToString("X2")+c.R.ToString("X2")+"&";
            string family=style.Family.Replace("{","").Replace("}","").Replace("\\","").Replace("\n"," ").Replace("\r"," ");
            for(int j=0;j+1<points.Length;j++){
                double t=points[j],next=points[j+1];var p=At(t-start,duration-(t-start));
                double x=w/2,cy=y+bh/2+p.Offset,scale=p.Scale;
                if(style.BackgroundOpacity>.001)
                    Event(ass,0,t,next,@"\an7\bord0\shad0\1c&H000000&\alpha"+Alpha(p.Alpha*Limit(style.BackgroundOpacity))+@"\pos("+N(x-bw*scale/2)+","+N(cy-bh*scale/2)+@")\p1",
                        RoundBox(bw*scale,bh*scale,r*scale));
                for(int i=0;i<lines.Length;i++){
                    string txt=AssText(lines[i]);if(i==0&&p.Visible<stops.Length){int stop=stops[p.Visible];txt=AssText(lines[i].Substring(0,stop))+@"{\alpha&HFF&}"+AssText(lines[i].Substring(stop));}
                    string tags=@"\an5\q2\bord0\shad0\fn"+family+@"\b"+(style.Bold?"1":"0")+@"\fs"+N(sizes[i]*scale)+@"\1c"+rgb+@"\alpha"+Alpha(p.Alpha)+@"\pos("+N(x)+","+N(cy+(centerY[i]-bh/2)*scale)+")";
                    Event(ass,1,t,next,tags,txt);
                }
            }
        }
    }
    internal sealed class CaptionVisual:FrameworkElement
    {
        CaptionLayout layout;CaptionLayout.Pose pose;CaptionAppearance last;string content;double w,h;bool top;
        internal void Update(EffectsSettings s,string text,double width,double height,double elapsed,double remaining)
        {
            if(String.IsNullOrEmpty(text)){Clear();return;}
            bool changed=layout==null||last!=s.SubtitleStyle||text!=content||w!=width||h!=height||top!=s.SubtitleTop;
            if(changed){
                last=s.SubtitleStyle;content=text;w=Width=width;h=Height=height;top=s.SubtitleTop;
                layout=new CaptionLayout(CaptionAppearance.Read(s),text,width,height,top);
            }
            var next=layout.At(elapsed,remaining);
            if(changed || !pose.Same(next)){pose=next;InvalidateVisual();}
        }
        internal void Clear(){if(layout!=null){layout=null;content=null;InvalidateVisual();}}
        protected override void OnRender(DrawingContext dc){base.OnRender(dc);if(layout!=null)layout.Draw(dc,pose);}
    }
}
