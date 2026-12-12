using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace DogSC
{
    public partial class EffectsSettings
    {
        [Browsable(false)] public string PatternId {get;set;}
        double patternScale=1,patternOpacity=1;
        [Browsable(false)] public double PatternScale{get{return patternScale;}set{patternScale=Double.IsNaN(value)||Double.IsInfinity(value)?1:Math.Max(.1,value);}}
        [Browsable(false)] public double PatternOpacity{get{return patternOpacity;}set{patternOpacity=Double.IsNaN(value)?1:Math.Max(0,Math.Min(1,value));}}
        [Browsable(false)] public string Mockup{get;set;}
        [Browsable(false)] public string MockupTitle{get;set;}
    }
    internal static class EffectsArtwork
    {
        internal static readonly string[] Patterns={"obsidianGrid","engineeringWhiteGrid","midnightDots","architecturalDots","isometricMesh"};
        internal static readonly string[] Flows={"cyberDriftGrid","starfieldDots","auroraFluid"};
        internal static bool Dynamic(string id){return Array.IndexOf(Flows,id)>=0;}
        static Color C(int value){return Color.FromArgb(255,(value>>16)&255,(value>>8)&255,value&255);}
        internal static GraphicsPath Round(RectangleF r,float radius)
        {
            var shape=new GraphicsPath();float d=Math.Min(Math.Min(r.Width,r.Height),radius*2);
            if(d<1){shape.AddRectangle(r);return shape;}
            shape.AddArc(r.X,r.Y,d,d,180,90);shape.AddArc(r.Right-d,r.Y,d,d,270,90);shape.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);shape.AddArc(r.X,r.Bottom-d,d,d,90,90);shape.CloseFigure();return shape;
        }
        internal static void Fill(Graphics g,Color c,RectangleF rect,float radius)
        {
            using(var b=new SolidBrush(c))using(var path=Round(rect,radius))g.FillPath(b,path);
        }
        static void Glow(Graphics g,float x,float y,float w,float h,Color c)
        {
            using(var path=new GraphicsPath())
            {
                path.AddEllipse(x,y,w,h);
                using(var brush=new PathGradientBrush(path)){brush.CenterColor=c;brush.SurroundColors=new[]{Color.FromArgb(0,c)};g.FillPath(brush,path);}
            }
        }
        internal static void Pattern(Graphics g,int w,int h,string id,double scale,double opacity,double time,bool tile)
        {
            if(String.IsNullOrEmpty(id))return;
            bool light=id=="engineeringWhiteGrid" || id=="architecturalDots";
            int alpha=(int)(Math.Max(0,Math.Min(1,opacity))*255);
            var bg=light?C(0xF5F4F1):(id=="auroraFluid"?C(0x09142E):C(0x0D0E11));
            using(var baseColor=new SolidBrush(bg))g.FillRectangle(baseColor,0,0,w,h);g.SmoothingMode=SmoothingMode.AntiAlias;
            float shortSide=Math.Min(w,h);float cell=Math.Max(3,(float)((tile?shortSide/5:shortSide/24)*Math.Max(.2,Math.Min(5,scale))));
            double phase=time*.29;
            float dx=(float)Math.Sin(phase)*cell*.8f,dy=(float)Math.Cos(phase)*cell*.8f;
            if(!Dynamic(id)){dx=0;dy=0;}
            if(id=="auroraFluid")
            {
                Glow(g,-w*.2f+dx,-h*.55f+dy,w*1.4f,h*1.65f,Color.FromArgb(alpha,C(0x2955AB)));
                Glow(g,w*.22f-dx,h*.06f-dy,w*1.28f,h*1.42f,Color.FromArgb((int)(alpha*.88),C(0x4FA6AD)));
                return;
            }
            bool flow=Dynamic(id);
            if(flow && id=="cyberDriftGrid")Glow(g,-w*.1f+dx,-h*.1f+dy,w*1.25f,h*1.22f,Color.FromArgb(alpha,C(0x4A3824)));
            Color ink=light?Color.FromArgb(alpha/2,C(0xBBBAB6)):Color.FromArgb(flow?alpha*3/4:alpha/2,flow?C(0xCAA87B):C(0x79736A));
            if(id=="midnightDots" || id=="architecturalDots" || id=="starfieldDots")
            {
                float dia=Math.Max(1,cell*.125f);using(var b=new SolidBrush(ink))for(float y=dy-cell/2;y<h+cell;y+=cell)for(float x=dx-cell/2;x<w+cell;x+=cell)g.FillEllipse(b,x,y,dia,dia);
            }
            else using(var p=new Pen(ink,Math.Max(.6f,cell*.025f)))
            {
                if(id=="isometricMesh")for(float x=-h;x<w+h;x+=cell){g.DrawLine(p,x,0,x+h,h);g.DrawLine(p,x,h,x+h,0);}
                else {for(float x=dx-cell;x<w;x+=cell)g.DrawLine(p,x,0,x,h);for(float y=dy-cell;y<h;y+=cell)g.DrawLine(p,0,y,w,y);}
            }
        }
        internal static void Chrome(Graphics g,int w,int h,int cw,int ch,EffectsSettings s)
        {
            string m=s.Mockup;
            if(String.IsNullOrWhiteSpace(m)||m=="none")return;
            float x=(w-cw)/2f,y=(h-ch)/2f;bool dark=m.EndsWith("Dark")||m.StartsWith("device");float r=Math.Max(1,Math.Min(w,h)*.014f);
            if(m.StartsWith("device")) {
                float edge=Math.Max(2,Math.Min(w,h)*(m.StartsWith("devicePhone")?.016f:.021f));
                Fill(g,C(0x77787C),new RectangleF(x-edge-1,y-edge-1,cw+2*edge+2,ch+2*edge+2),r+edge);
                Fill(g,C(0x17181B),new RectangleF(x-edge,y-edge,cw+2*edge,ch+2*edge),r+edge);return;
            }
            bool browser=m.StartsWith("browser");float bar=Math.Max(3,Math.Min(h*.07f,cw*(browser?.055f:.038f)));
            Fill(g,dark?C(0x27282A):C(0xF3F3F5),new RectangleF(x,y-bar,cw,ch+bar),r);
            float d=bar*.24f;var colors=new[]{C(0xFF6159),C(0xFFBD2E),C(0x28C940)};
            for(int i=0;i<3;i++)using(var b=new SolidBrush(colors[i]))g.FillEllipse(b,x+bar*.38f+i*d*1.55f,y-bar*.5f-d/2,d,d);
            if(browser)Fill(g,dark?C(0x3F4043):C(0xDDDDE0),new RectangleF(x+cw*.24f,y-bar*.79f,cw*.52f,bar*.58f),bar*.22f);
            if(!String.IsNullOrWhiteSpace(s.MockupTitle))using(var font=new Font("Microsoft YaHei UI",Math.Max(3,bar*.37f),GraphicsUnit.Pixel))
            using(var text=new SolidBrush(dark?Color.White:C(0x45464A)))using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
                g.DrawString(s.MockupTitle,font,text,new RectangleF(x+cw*.13f,y-bar,cw*.74f,bar),fmt);
        }
        internal static Bitmap RenderPreview(EffectsSettings s,int w,int h,double seconds,bool decoration=true)
        {
            var bmp=new Bitmap(Math.Max(2,w),Math.Max(2,h),PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(bmp))
            {
                bool video=LoopingWallpaper.IsVideo(s.BackgroundFile);
                g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(video?Color.Transparent:ColorTranslator.FromHtml(s.Background));
                Pattern(g,w,h,s.PatternId,s.PatternScale,s.PatternOpacity,seconds,false);
                if(!video && !String.IsNullOrEmpty(s.BackgroundFile) && File.Exists(s.BackgroundFile))using(var img=Image.FromFile(s.BackgroundFile))
                {
                    float scale=Math.Max(w/(float)img.Width,h/(float)img.Height);
                    g.DrawImage(img,(w-img.Width*scale)/2,(h-img.Height*scale)/2,img.Width*scale,img.Height*scale);
                }
                double pad=Math.Min(w,h)*s.Padding/100,factor=Math.Min(1-2*pad/w,1-2*pad/h);
                if(decoration)Chrome(g,w,h,(int)Math.Round(w*factor),(int)Math.Round(h*factor),s);
            }
            return bmp;
        }
        internal static Bitmap RenderDecoration(EffectsSettings s,int w,int h){
            var bmp=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
            double pad=Math.Min(w,h)*s.Padding/100,factor=Math.Min(1-2*pad/w,1-2*pad/h);
            using(var g=Graphics.FromImage(bmp)){g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.Transparent);
                Chrome(g,w,h,(int)Math.Round(w*factor),(int)Math.Round(h*factor),s);}
            return bmp;
        }
    }
}

