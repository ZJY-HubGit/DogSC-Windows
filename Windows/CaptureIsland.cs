using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DogSC
{
    internal static class CaptureStyle {
        internal static bool Dark {get{try{return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0;}catch{return false;}}}
        internal static Color Surface(bool dark){return dark?Color.FromArgb(45,45,43):Color.White;}
        internal static Color Ink(bool dark){return dark?Color.FromArgb(236,236,233):Color.FromArgb(28,28,27);}
        internal static Color Well(bool dark){return dark?Color.FromArgb(62,62,60):Color.FromArgb(235,235,235);}
        internal static GraphicsPath Shape(float x,float y,float w,float h,float r){
            var s=new GraphicsPath();float d=Math.Min(2*r,Math.Min(w,h));if(d<=1){s.AddRectangle(new RectangleF(x,y,w,h));return s;}
            s.AddArc(x,y,d,d,180,90);s.AddArc(x+w-d,y,d,d,270,90);s.AddArc(x+w-d,y+h-d,d,d,0,90);s.AddArc(x,y+h-d,d,d,90,90);s.CloseFigure();return s;
        }
        internal static void Fill(Graphics g,Color color,float x,float y,float w,float h,float r){using(var b=new SolidBrush(color))using(var p=Shape(x,y,w,h,r))g.FillPath(b,p);}
    }
    internal sealed class CaptureIslandButton : Button {
        internal string Kind,Caption="";internal bool Live=true,Dark;internal float ScaleFactor=1;
        internal int Badge;internal double Level;
        bool hot;
        internal CaptureIslandButton(string kind,string label){
            Kind=kind;AccessibleName=label;AccessibleRole=AccessibleRole.PushButton;
            FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;TabStop=true;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hot=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e){
            Graphics g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(CaptureStyle.Surface(Dark));
            float d=ScaleFactor,w=Width/d,h=Height/d;g.ScaleTransform(d,d);float cx=w/2,cy=h/2;
            var ink=Enabled?(Live?CaptureStyle.Ink(Dark):Dark?Color.FromArgb(122,122,120):Color.Gray):Color.Gray;
            if(Kind=="mode")CaptureStyle.Fill(g,CaptureStyle.Well(Dark),0,cy-20,w,40,10);
            else if(hot && Kind!="grip" && Kind!="elapsed")CaptureStyle.Fill(g,CaptureStyle.Well(Dark),1,1,w-2,h-2,9);
            if(Kind=="record" || Kind=="stop"){
                float size=Kind=="record"?38:36;CaptureStyle.Fill(g,Color.FromArgb(255,69,59),cx-size/2,cy-size/2,size,size,10);
                CaptureStyle.Fill(g,Color.White,cx-6,cy-6,12,12,Kind=="record"?6:2.5f);return;
            }
            using(var p=new Pen(ink,1.7f))using(var b=new SolidBrush(ink)){
                p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
                if(Kind=="mode"){
                    string symbol=Caption=="窗口"?"window":Caption=="区域"?"spotlight":Caption=="设备"?"portrait":"display";
                    g.DrawImage(MacUi.Glyph(symbol,Math.Max(12,(int)(18*d)),ink),12,cy-9,18,18);
                    using(var font=CanvasFont(13,true))using(var align=new StringFormat{LineAlignment=StringAlignment.Center})
                        g.DrawString(PortLocale.T(Caption),font,b,new RectangleF(38,0,w-38,h),align);
                }else if(Kind=="mic"){
                    if(Live && Level>.01)using(var ring=new Pen(Color.FromArgb(75,216,139),1.5f)){float r=(float)(12+3*Math.Min(1,Level));g.DrawEllipse(ring,cx-r,cy-r,r*2,r*2);}
                    CaptureStyle.Fill(g,ink,cx-3,cy-8,6,11,3);g.DrawArc(p,cx-5.7f,cy-5.5f,11.4f,12,0,180);g.DrawLine(p,cx,cy+6,cx,cy+8);g.DrawLine(p,cx-3,cy+8,cx+3,cy+8);
                }else if(Kind=="camera"){using(var r=CaptureStyle.Shape(cx-9,cy-5.5f,12,11,2))g.DrawPath(p,r);g.DrawPolygon(p,new[]{new PointF(cx+3,cy-2),new PointF(cx+8,cy-5),new PointF(cx+8,cy+5),new PointF(cx+3,cy+2)});}
                else if(Kind=="sound"){g.FillPolygon(b,new[]{new PointF(cx-8,cy-3),new PointF(cx-5,cy-3),new PointF(cx,cy-7),new PointF(cx,cy+7),new PointF(cx-5,cy+3),new PointF(cx-8,cy+3)});
                    if(Live){g.DrawArc(p,cx-2,cy-5,8,10,-55,110);g.DrawArc(p,cx-2,cy-8,13,16,-55,110);}}
                else if(Kind=="more"){for(int i=-1;i<=1;i++)g.FillEllipse(b,cx-1.6f+i*5,cy-1.6f,3.2f,3.2f);}
                else if(Kind=="grip"){for(int i=0;i<2;i++)for(int j=0;j<3;j++)g.FillEllipse(b,cx-3.5f+i*5,cy-6+j*5,2,2);}
                else if(Kind=="marker"){g.FillPolygon(b,new[]{new PointF(cx-4.5f,cy-6),new PointF(cx+4.5f,cy-6),new PointF(cx+4.5f,cy+6),new PointF(cx,cy+3),new PointF(cx-4.5f,cy+6)});
                    if(Badge>0)using(var ff=CanvasFont(9,true))g.DrawString(Badge.ToString(),ff,b,cx+5,cy-14);}
                else if(Kind=="memo"){for(int i=-1;i<=1;i++)g.DrawLine(p,cx-6,cy+i*4,cx+(i==1?1:6),cy+i*4);}
                else if(Kind=="pause"){CaptureStyle.Fill(g,ink,cx-5,cy-6,3.5f,12,1);CaptureStyle.Fill(g,ink,cx+1.5f,cy-6,3.5f,12,1);}
                else if(Kind=="play"){g.FillPolygon(b,new[]{new PointF(cx-4,cy-7),new PointF(cx+6,cy),new PointF(cx-4,cy+7)});}
                else if(Kind=="elapsed"){CaptureStyle.Fill(g,Live?Color.FromArgb(255,69,59):Color.Gray,0,cy-3.5f,7,7,4);
                    using(var font=CanvasFont(15,true))using(var align=new StringFormat{LineAlignment=StringAlignment.Center})g.DrawString(Caption,font,b,new RectangleF(14,0,w-14,h),align);}
                else if(Kind=="progress"){using(var font=CanvasFont(13,true))using(var align=new StringFormat{LineAlignment=StringAlignment.Center,Alignment=StringAlignment.Center})g.DrawString(Caption,font,b,new RectangleF(0,0,w,h),align);}
                if(!Live && (Kind=="mic" || Kind=="camera" || Kind=="sound")){using(var erase=new Pen(CaptureStyle.Surface(Dark),3))g.DrawLine(erase,cx-7,cy-8,cx+8,cy+7);g.DrawLine(p,cx-7,cy-8,cx+8,cy+7);}
                if(Focused && ShowFocusCues){using(var outline=new Pen(Color.FromArgb(195,99,64),1))using(var path=CaptureStyle.Shape(1,1,w-2,h-2,9))g.DrawPath(outline,path);}
            }
        }
        static Font CanvasFont(float size,bool bold){var shared=MacUi.Font(size,bold);return new Font(shared.FontFamily,size,shared.Style,GraphicsUnit.Pixel);}
        internal event Action<int> Step;
        protected override bool IsInputKey(Keys key){return Kind=="mode" && new[]{Keys.Right,Keys.Left,Keys.Down,Keys.Up}.Contains(key&Keys.KeyCode)||base.IsInputKey(key);}
        protected override void OnKeyDown(KeyEventArgs e){if(Kind=="mode" && (e.KeyCode==Keys.Right||e.KeyCode==Keys.Left||e.KeyCode==Keys.Up||e.KeyCode==Keys.Down)){if(Step!=null)Step(e.KeyCode==Keys.Right||e.KeyCode==Keys.Down?1:-1);e.Handled=true;}else base.OnKeyDown(e);}
        protected override void OnMouseWheel(MouseEventArgs e){if(Kind=="mode" && Step!=null)Step(e.Delta>0?-1:1);else base.OnMouseWheel(e);}
    }

    internal sealed class CaptureChoice : Button {
        internal string Glyph,Shortcut;internal bool Toggle,Selected,Dark,Arrow;internal float Ratio;
        bool hover;
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.Clear(CaptureStyle.Surface(Dark));g.SmoothingMode=SmoothingMode.AntiAlias;
            Color ink=Enabled?CaptureStyle.Ink(Dark):Dark?Color.FromArgb(139,139,136):Color.FromArgb(132,132,130);
            if(Enabled && (hover || (Focused && ShowFocusCues)))CaptureStyle.Fill(g,CaptureStyle.Well(Dark),0,0,Width-1,Height-1,9*Ratio);
            int d=(int)Math.Round(16*Ratio),x=(int)Math.Round(8*Ratio),left=x;
            if(!String.IsNullOrEmpty(Glyph) || Selected&&!Toggle){
                var image=MacUi.Glyph(String.IsNullOrEmpty(Glyph)?"check":Glyph,d,Selected&&!Toggle?Color.SeaGreen:ink);
                g.DrawImageUnscaled(image,x,(Height-d)/2);left+=(int)Math.Round(28*Ratio);
            }else if(!Toggle)left+=(int)Math.Round(28*Ratio);
            int right=Toggle?(int)(47*Ratio):Arrow?(int)(30*Ratio):x;
            if(!String.IsNullOrEmpty(Shortcut)){
                var flags=TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.Right|TextFormatFlags.SingleLine;
                int keyWidth=TextRenderer.MeasureText(g,Shortcut,Font,Size.Empty,flags).Width;
                TextRenderer.DrawText(g,Shortcut,Font,new Rectangle(Width-right-keyWidth,0,keyWidth,Height),Dark?Color.Silver:Color.Gray,flags);
                right+=keyWidth+x;
            }
            TextRenderer.DrawText(g,Text,Font,new Rectangle(left,0,Math.Max(0,Width-left-right),Height),ink,
                TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
            if(Toggle){float w=29*Ratio,h=17*Ratio,tx=Width-x-w,ty=(Height-h)/2;
                CaptureStyle.Fill(g,Selected?Color.FromArgb(75,211,136):Dark?Color.DimGray:Color.FromArgb(192,192,190),tx,ty,w,h,h/2);
                CaptureStyle.Fill(g,Color.White,tx+(Selected?w-h+Ratio:Ratio),ty+Ratio,h-2*Ratio,h-2*Ratio,h/2);
            }else if(Arrow){int sz=(int)(12*Ratio);g.DrawImageUnscaled(MacUi.Glyph("chevron",sz,Color.Gray),Width-x-sz,(Height-sz)/2);}
        }
    }
    internal sealed class CapturePopover : Form {
        readonly FlowLayoutPanel rows;readonly Font mainFont,titleFont;internal readonly bool Dark;readonly int width;readonly float dpi;
        internal CapturePopover(int logicalWidth,bool dark,float scale){
            Dark=dark;dpi=scale;width=(int)Math.Round(logicalWidth*dpi);FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
            BackColor=CaptureStyle.Surface(dark);ForeColor=CaptureStyle.Ink(dark);AutoScaleMode=AutoScaleMode.None;
            var reg=MacUi.Font(13);var bold=MacUi.Font(15,true);mainFont=new Font(reg.FontFamily,13*dpi,reg.Style,GraphicsUnit.Pixel);titleFont=new Font(bold.FontFamily,15*dpi,bold.Style,GraphicsUnit.Pixel);
            Font=mainFont;rows=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,WrapContents=false,Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(I(9))};
            Controls.Add(rows);KeyPreview=true;KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close();};
            Deactivate+=delegate{if(Visible && !IsDisposed && IsHandleCreated)BeginInvoke(new Action(()=>{if(!IsDisposed && !ContainsFocus && Form.ActiveForm!=this)Close();}));};
        }
        int I(double n){return (int)Math.Round(n*dpi);}
        internal Button Row(string label,Action action,bool selected=false,string glyph=null,bool toggle=false,bool arrow=false){
            var b=new CaptureChoice{Text=PortLocale.T(label),AccessibleName=PortLocale.T(label),Glyph=glyph,Toggle=toggle,Selected=selected,Dark=Dark,Arrow=arrow,Ratio=dpi,
                Font=mainFont,TextAlign=ContentAlignment.MiddleLeft,FlatStyle=FlatStyle.Flat,Width=width-I(22),Height=I(toggle?34:36),Margin=new Padding(0)};
            b.FlatAppearance.BorderSize=0;b.Click+=delegate{Close();action();};rows.Controls.Add(b);return b;
        }
        internal void Title(string text){rows.Controls.Add(new Label{Text=PortLocale.T(text),Font=titleFont,Width=width-I(22),Height=I(36),TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(I(8),0,0,0)});}
        internal void Rule(){rows.Controls.Add(new Panel{BackColor=CaptureStyle.Well(Dark),Width=width-I(30),Height=Math.Max(1,I(1)),Margin=new Padding(I(6),I(4),0,I(4))});}
        internal void Field(Control c,int height){c.Width=width-I(25);c.Height=I(height);c.Margin=new Padding(I(3),I(3),0,I(3));rows.Controls.Add(c);}
        internal void ShowAt(Form parent,Control anchor){
            var button=anchor.RectangleToScreen(anchor.ClientRectangle);
            ShowNear(parent,button,button.Left+button.Width/2-width/2,I(9));
        }
        internal void ShowAtPoint(Form parent,Point screenPoint){
            ShowNear(parent,new Rectangle(screenPoint,Size.Empty),screenPoint.X,I(2));
        }
        void ShowNear(Form parent,Rectangle anchor,int left,int gap){
            int desired=I(18)+rows.Controls.Cast<Control>().Sum(c=>c.Height+c.Margin.Vertical);
            Rectangle screen=Screen.FromPoint(new Point(anchor.Left+anchor.Width/2,anchor.Top)).WorkingArea;
            ClientSize=new Size(Math.Min(width,screen.Width),Math.Min(desired,Math.Max(1,screen.Height-I(12))));
            int reduction=width-ClientSize.Width+(desired>ClientSize.Height?Math.Max(I(18),SystemInformation.VerticalScrollBarWidth):0);
            if(reduction>0)foreach(Control c in rows.Controls)c.Width=Math.Max(1,c.Width-reduction);
            int top=anchor.Bottom+gap;
            if(top+Height>screen.Bottom)top=anchor.Top-gap-Height;
            Location=new Point(Math.Max(screen.Left,Math.Min(screen.Right-Width,left)),Math.Max(screen.Top,top));
            using(var shape=CaptureStyle.Shape(0,0,Width,Height,I(14)))Region=new Region(shape);
            Show(parent);
        }
        protected override bool ProcessCmdKey(ref Message message,Keys key){
            if(ActiveControl is CaptureChoice && (key==Keys.Up || key==Keys.Down || key==Keys.Home || key==Keys.End)){
                var options=rows.Controls.OfType<CaptureChoice>().Where(c=>c.Enabled).ToList();
                if(options.Count>0){
                    int index=options.IndexOf((CaptureChoice)ActiveControl);
                    int next=key==Keys.Home?0:key==Keys.End?options.Count-1:(index+(key==Keys.Down?1:-1)+options.Count)%options.Count;
                    options[next].Focus();rows.ScrollControlIntoView(options[next]);
                }
                return true;
            }
            return base.ProcessCmdKey(ref message,key);
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing){mainFont.Dispose();titleFont.Dispose();}}
        protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ClassStyle|=0x20000;return cp;}}
    }
}





