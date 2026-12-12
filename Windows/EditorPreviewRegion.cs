using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace DogSC
{
    internal sealed class EditorPreviewRegion : Canvas
    {
        readonly bool blur;
        readonly Rectangle softened;
        readonly Path shade;
        readonly RectangleGeometry crop=new RectangleGeometry(),bounds=new RectangleGeometry();
        readonly DrawingGroup content=new DrawingGroup();
        readonly GeometryDrawing background;
        readonly DrawingBrush composite;
        sealed class Part
        {
            public FrameworkElement Element;
            public int Z;
            public readonly RectangleGeometry Bounds=new RectangleGeometry();
            public readonly MatrixTransform Transform=new MatrixTransform();
            public readonly DrawingGroup Drawing=new DrawingGroup();
            public Part(FrameworkElement element){
                Element=element;Drawing.Transform=Transform;
                Drawing.Children.Add(new GeometryDrawing(new VisualBrush(element){Stretch=Stretch.Fill},null,Bounds));
            }
        }
        readonly List<Part> parts=new List<Part>();
        public EditorPreviewRegion(bool soften)
        {
            blur=soften;IsHitTestVisible=false;
            if(blur){
                Clip=crop;
                background=new GeometryDrawing(null,null,bounds);content.Children.Add(background);
                composite=new DrawingBrush(content){Stretch=Stretch.Fill,ViewboxUnits=BrushMappingMode.Absolute};
                softened=new Rectangle{Fill=composite,Effect=new BlurEffect{KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
                Children.Add(softened);
            }else{
                shade=new Path{Fill=new SolidColorBrush(Color.FromArgb(98,0,0,0)),Data=new CombinedGeometry(GeometryCombineMode.Exclude,bounds,crop)};
                Children.Add(shade);
            }
        }
        public void Update(Canvas root,int z,EffectLayer l,double w,double h,double pixelScale)
        {
            Width=w;Height=h;double bw=Math.Max(1,Math.Min(w,w*l.Width/100)),bh=Math.Max(1,Math.Min(h,h*l.Height/100));
            double x=Math.Max(0,Math.Min(w-bw,w*l.X/100-bw/2)),y=Math.Max(0,Math.Min(h-bh,h*l.Y/100-bh/2));
            var area=new Rect(x,y,bw,bh);if(crop.Rect!=area)crop.Rect=area;
            var full=new Rect(0,0,w,h);if(bounds.Rect!=full)bounds.Rect=full;
            if(!blur)return;
            softened.Width=w;softened.Height=h;((BlurEffect)softened.Effect).Radius=Math.Max(1,Math.Min(32,16*pixelScale));
            if(composite.Viewbox!=full)composite.Viewbox=full;
            if(background.Brush!=root.Background)background.Brush=root.Background;
            // A live VisualBrush follows the source's frames. Keep it connected when only its
            // size, placement or transform changes, and rebuild z-order only for added/removed tracks.
            bool changed=false;int used=0;
            foreach(UIElement child in root.Children){
                var el=child as FrameworkElement;if(el==null || el==this || el.Visibility!=Visibility.Visible)continue;
                int childZ=Panel.GetZIndex(el);if(childZ>=z)continue;
                double ew=el.Width,eh=el.Height;if(Double.IsNaN(ew)||Double.IsNaN(eh)||ew<=0||eh<=0)continue;
                Part part;
                if(used<parts.Count && parts[used].Element==el)part=parts[used];
                else{
                    part=new Part(el);
                    if(used==parts.Count)parts.Add(part);else parts[used]=part;
                    changed=true;
                }
                used++;
                if(part.Z!=childZ){part.Z=childZ;changed=true;}
                var rect=new Rect(0,0,ew,eh);if(part.Bounds.Rect!=rect)part.Bounds.Rect=rect;
                double left=GetLeft(el),top=GetTop(el);
                var matrix=el.RenderTransform==null?Matrix.Identity:el.RenderTransform.Value;
                matrix.Translate(Double.IsNaN(left)?0:left,Double.IsNaN(top)?0:top);
                if(part.Transform.Matrix!=matrix)part.Transform.Matrix=matrix;
            }
            if(parts.Count>used){parts.RemoveRange(used,parts.Count-used);changed=true;}
            if(changed){
                content.Children.Clear();content.Children.Add(background);
                foreach(var part in parts.OrderBy(p=>p.Z))content.Children.Add(part.Drawing);
            }
        }
    }
}
