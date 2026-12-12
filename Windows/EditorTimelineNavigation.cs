using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DogSC
{
    internal sealed class EditorTimelineNavigation : Control
    {
        readonly EditorTimeline timeline;
        float grab;
        public EditorTimelineNavigation(EditorTimeline owner){
            timeline=owner;Dock=DockStyle.Bottom;DoubleBuffered=true;TabStop=true;
            AccessibleRole=AccessibleRole.ScrollBar;AccessibleName="水平滚动时间线";
        }
        RectangleF Rail { get {
            float s=EditorDpi.Scale(this),x=timeline.LabelWidth,y=Height/2f;
            return new RectangleF(x,y-2*s,Math.Max(1,Width-x-8*s),4*s);
        } }
        RectangleF Thumb { get {
            var rail=Rail;float width=Math.Min(rail.Width,Math.Max(16*EditorDpi.Scale(this),rail.Width/(float)timeline.ZoomLevel));
            float travel=rail.Width-width;
            return new RectangleF(rail.X+travel*(float)timeline.ViewFraction,rail.Y,width,rail.Height);
        } }
        protected override void OnPaint(PaintEventArgs e){
            bool dark=PortPreferences.Dark;var g=e.Graphics;
            g.Clear(MacUi.Panel);g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var bg=new SolidBrush(dark?Color.FromArgb(61,61,61):Color.FromArgb(237,236,235)))
            using(var fg=new SolidBrush(dark?Color.FromArgb(129,127,125):Color.FromArgb(191,188,187)))
            using(var r=EditorChip.Shape(Rail,Rail.Height/2))using(var t=EditorChip.Shape(Thumb,Thumb.Height/2)){
                g.FillPath(bg,r);g.FillPath(fg,t);
            }
        }
        void Pan(int x){var rail=Rail;float travel=rail.Width-Thumb.Width;if(travel>0)timeline.PanFraction((x-grab-rail.X)/travel);}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);if(e.Button!=MouseButtons.Left || e.X<Rail.Left)return;
            Focus();var t=Thumb;grab=e.X>=t.Left&&e.X<t.Right?e.X-t.Left:t.Width/2;Capture=true;Pan(e.X);
        }
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture)Pan(e.X);}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Capture=false;}
        protected override bool IsInputKey(Keys keys){return keys==Keys.Home||keys==Keys.End||keys==Keys.PageUp||keys==Keys.PageDown||base.IsInputKey(keys);}
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);double unit=1/Math.Max(1,timeline.ZoomLevel-1);
            switch(e.KeyCode){case Keys.Home:timeline.PanFraction(0);break;case Keys.End:timeline.PanFraction(1);break;
                case Keys.PageUp:timeline.PanFraction(timeline.ViewFraction-unit);break;case Keys.PageDown:timeline.PanFraction(timeline.ViewFraction+unit);break;default:return;}e.Handled=true;
        }
    }
}
