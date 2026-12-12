using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using W=System.Windows.Media;

namespace DogSC
{
    internal static class MacUi
    {
        internal static Button DialogButton(string text){
            return new Button{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                MinimumSize=new Size(0,30),Padding=new Padding(8,3,8,3)};
        }
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern int AddFontResourceEx(string file,uint flags,IntPtr reserved);
        static readonly object gate=new object();
        static readonly PrivateFontCollection collection=new PrivateFontCollection();
        static readonly Dictionary<string,Font> fonts=new Dictionary<string,Font>();
        static readonly Dictionary<string,Bitmap> images=new Dictionary<string,Bitmap>();
        static readonly Dictionary<string,string[]> paths=new Dictionary<string,string[]>();
        static FontFamily regular,semibold; static W.FontFamily wpf;
        static MacUi(){
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fonts");
            if(Directory.Exists(dir))foreach(var path in Directory.GetFiles(dir,"*.otf")){
                AddFontResourceEx(path,0x10,IntPtr.Zero);
                try{collection.AddFontFile(path);}catch(ArgumentException){}
                if(path.EndsWith("Regular.otf",StringComparison.OrdinalIgnoreCase)){
                    try{var ft=new W.GlyphTypeface(new Uri(path));string name=ft.FamilyNames.Values.First();wpf=new W.FontFamily(new Uri(dir+Path.DirectorySeparatorChar),"./#"+name);
                        regular=new FontFamily(name);
                    }catch(Exception){}
                }
            }
            var families=collection.Families;regular=families.FirstOrDefault(f=>f.Name.IndexOf("55",StringComparison.Ordinal)>=0)??regular??families.FirstOrDefault()??new FontFamily("Microsoft YaHei UI");
            semibold=families.FirstOrDefault(f=>f.Name.IndexOf("75",StringComparison.Ordinal)>=0)??regular;
            wpf=wpf??new W.FontFamily("Microsoft YaHei UI");
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("MacIcons")){
                if(stream!=null)using(var r=new StreamReader(stream)){string line;while((line=r.ReadLine())!=null){var d=line.Split('\t');if(d.Length==4)paths[d[0]]=d;}}
            }
        }
        public static W.FontFamily WpfFont {get{return wpf;}}
        public static Font Font(float logicalPx,bool bold=false){
            string id=logicalPx.ToString(System.Globalization.CultureInfo.InvariantCulture)+(bold?"b":"r");
            lock(gate){Font f;if(!fonts.TryGetValue(id,out f)){var family=bold?semibold:regular;
                try{f=new Font(family,logicalPx*.75f,bold&&family==regular&&family.IsStyleAvailable(FontStyle.Bold)?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Point);}
                catch(ArgumentException){f=new Font("Microsoft YaHei UI",logicalPx*.75f,bold?FontStyle.Bold:FontStyle.Regular);}
                fonts[id]=f;}return f;}
        }
        public static Color Ink{get{return PortPreferences.Dark?Color.FromArgb(240,240,244):Color.FromArgb(33,33,36);}}
        public static Color Quiet{get{return PortPreferences.Dark?Color.FromArgb(163,163,171):Color.FromArgb(112,112,120);}}
        public static Color Panel{get{return PortPreferences.Dark?Color.FromArgb(35,35,39):Color.FromArgb(251,251,252);}}
        public static Color Inset{get{return PortPreferences.Dark?Color.FromArgb(48,48,53):Color.FromArgb(239,239,242);}}
        static GraphicsPath Decode(string str){
            var drawing=new GraphicsPath(FillMode.Winding);
            if(str.Length==0)return drawing;
            var p=W.Geometry.Parse(str).GetFlattenedPathGeometry(.03,W.ToleranceType.Absolute);
            foreach(var fig in p.Figures){var points=new List<PointF>{new PointF((float)fig.StartPoint.X,(float)fig.StartPoint.Y)};
                foreach(var seg in fig.Segments){var line=seg as W.LineSegment;if(line!=null)points.Add(new PointF((float)line.Point.X,(float)line.Point.Y));
                    var poly=seg as W.PolyLineSegment;if(poly!=null)foreach(var pt in poly.Points)points.Add(new PointF((float)pt.X,(float)pt.Y));}
                if(points.Count<2)continue;drawing.StartFigure();drawing.AddLines(points.ToArray());if(fig.IsClosed)drawing.CloseFigure();
            }return drawing;
        }
        // Borrowed glyphs and fonts are immutable and live for the application lifetime.
        public static Bitmap Glyph(string kind,int pixels,Color color){
            pixels=Math.Max(1,Math.Min(256,pixels));string id=kind+"|"+pixels+"|"+color.ToArgb();
            lock(gate){Bitmap img;if(images.TryGetValue(id,out img))return img;
                img=new Bitmap(pixels,pixels,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);string[] data;
                if(!paths.TryGetValue(kind,out data))return img;
                using(var g=Graphics.FromImage(img))using(var ink=new SolidBrush(color))using(var soft=new SolidBrush(Color.FromArgb((int)(color.A*.18),color)))
                using(var outline=Decode(data[1]))using(var face=Decode(data[2]))using(var accent=Decode(data[3]))
                using(var pen=new Pen(color,pixels>=28?1.5f:Math.Max(1.25f,Math.Min(pixels*1.5f/20,1.6f))*20/pixels)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(pixels/20f,pixels/20f);pen.LineJoin=LineJoin.Round;pen.StartCap=pen.EndCap=LineCap.Round;
                    if(kind=="play"||kind=="pause"||kind=="stop"||kind=="starFilled")g.FillPath(ink,outline);
                    else {if(face.PointCount>0)g.FillPath(soft,face);if(accent.PointCount>0)g.FillPath(ink,accent);g.DrawPath(pen,outline);}
                }images[id]=img;return img;
            }
        }
        internal static GraphicsPath Round(RectangleF b,float r){
            var path=new GraphicsPath();float d=Math.Min(2*r,Math.Min(b.Width,b.Height));
            if(d<1){path.AddRectangle(b);return path;}
            path.AddArc(b.X,b.Y,d,d,180,90);path.AddArc(b.Right-d,b.Y,d,d,270,90);path.AddArc(b.Right-d,b.Bottom-d,d,d,0,90);path.AddArc(b.X,b.Bottom-d,d,d,90,90);path.CloseFigure();return path;
        }
    }
}
