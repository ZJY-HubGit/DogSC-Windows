using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DogSC
{
    public partial class EditorForm
    {
        TableLayoutPanel captionButtons;
        Button maximizeButton,closeButton;

        TableLayoutPanel CreateCaptionButtons(){
            var panel=new TableLayoutPanel{Dock=DockStyle.Right,Width=138,RowCount=1,ColumnCount=3,
                Margin=Padding.Empty,Padding=Padding.Empty,TabStop=false};
            for(int i=0;i<3;i++)panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));

            // Windows 11 and 10 both supply these caption symbols at the same code points.
            var font=new Font("Segoe Fluent Icons",7.5f,FontStyle.Regular,GraphicsUnit.Point);
            if(font.Name!="Segoe Fluent Icons"){font.Dispose();font=new Font("Segoe MDL2 Assets",7.5f,FontStyle.Regular,GraphicsUnit.Point);}
            panel.Font=font;panel.Disposed+=delegate{font.Dispose();};
            AddCaptionButton(panel,0,"CaptionMinimize","\uE921",()=>WindowState=FormWindowState.Minimized);
            maximizeButton=AddCaptionButton(panel,1,"CaptionMaximize","\uE922",Maximize);
            closeButton=AddCaptionButton(panel,2,"CaptionClose","\uE8BB",Close);
            closeButton.MouseEnter+=delegate{closeButton.ForeColor=Color.White;};
            closeButton.MouseLeave+=delegate{closeButton.ForeColor=Ink;};
            return panel;
        }

        static Button AddCaptionButton(TableLayoutPanel panel,int column,string name,string glyph,Action click){
            var button=new Button{Name=name,Text=glyph,Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=Padding.Empty,
                FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,UseMnemonic=false,AccessibleRole=AccessibleRole.PushButton};
            button.FlatAppearance.BorderSize=0;
            button.Click+=delegate{click();};
            panel.Controls.Add(button,column,0);
            return button;
        }

        void CaptionLabel(Button button,string chinese,string english){
            string label=PortPreferences.English?english:chinese;
            if(button.AccessibleName==label)return;
            button.AccessibleName=label;shellTips.SetToolTip(button,label);
        }

        void UpdateMaximizeButton(){
            bool maximized=WindowState==FormWindowState.Maximized;
            string glyph=maximized?"\uE923":"\uE922";
            if(maximizeButton.Text!=glyph)maximizeButton.Text=glyph;
            CaptionLabel(maximizeButton,maximized?"还原":"最大化",maximized?"Restore":"Maximize");
        }

        void ApplyCaptionTheme(){
            captionButtons.BackColor=Surface;
            foreach(Button b in captionButtons.Controls){
                bool close=b==closeButton;
                b.BackColor=Surface;b.ForeColor=Ink;
                b.FlatAppearance.MouseOverBackColor=close?Color.FromArgb(196,43,28):PortPreferences.Dark?Color.FromArgb(60,60,60):Color.FromArgb(231,231,231);
                b.FlatAppearance.MouseDownBackColor=close?Color.FromArgb(165,32,24):PortPreferences.Dark?Color.FromArgb(52,52,52):Color.FromArgb(218,218,218);
            }
            CaptionLabel((Button)captionButtons.GetControlFromPosition(0,0),"最小化","Minimize");
            CaptionLabel(closeButton,"关闭","Close");UpdateMaximizeButton();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MinMaxInfo {public Point Reserved,MaxSize,MaxPosition,MinTrackSize,MaxTrackSize;}

        static void SetMaximizedWorkArea(IntPtr hwnd,IntPtr address){
            var monitor=Screen.FromHandle(hwnd);
            var area=monitor.WorkingArea;
            var info=(MinMaxInfo)Marshal.PtrToStructure(address,typeof(MinMaxInfo));
            info.MaxPosition=new Point(area.Left-monitor.Bounds.Left,area.Top-monitor.Bounds.Top);
            info.MaxSize=new Point(area.Width,area.Height);
            Marshal.StructureToPtr(info,address,false);
        }
    }
}
