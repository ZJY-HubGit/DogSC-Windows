using System;using System.Collections.Generic;using System.Diagnostics;using System.Drawing;using System.Runtime.InteropServices;using System.Text;
namespace DogSC {
    internal static class CaptureNative {
        internal delegate bool EnumProc(IntPtr hwnd,IntPtr parameter);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumProc call,IntPtr param);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int GetWindowText(IntPtr h,StringBuilder sb,int n);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr h,out Rect rect);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr h,ref Point p);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr h,int id);
        [DllImport("user32.dll")] internal static extern bool SetWindowDisplayAffinity(IntPtr h,uint value);
        [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int Left,Top,Right,Bottom; }
        internal static Rectangle ClientBounds(IntPtr hwnd) {
            Rect rect; Point p=Point.Empty;
            if(!GetClientRect(hwnd,out rect) || !ClientToScreen(hwnd,ref p))return Rectangle.Empty;
            return new Rectangle(p.X,p.Y,rect.Right-rect.Left,rect.Bottom-rect.Top);
        }
        internal sealed class Target {
            internal IntPtr Hwnd; internal Rectangle Bounds; internal string Name;
            public override string ToString(){return Name;}
        }
        internal static List<Target> Windows() {
            var list=new List<Target>(); int own=Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr h,IntPtr p){
                uint pid; GetWindowThreadProcessId(h,out pid);
                if(pid==own || !IsWindowVisible(h))return true;
                var s=new StringBuilder(1024); GetWindowText(h,s,s.Capacity);
                Rectangle b=ClientBounds(h);
                if(s.Length>0 && b.Width>1 && b.Height>1)list.Add(new Target {Hwnd=h,Name=s.ToString()});
                return true;
            },IntPtr.Zero);
            return list;
        }
    }

}
