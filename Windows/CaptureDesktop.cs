using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DogSC
{
    internal static class CaptureDesktop
    {
        // FFmpeg creates its D3D11 device on the default adapter. Match the selected
        // display against that adapter's outputs, never assume WinForms enumeration order.
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetAt(IntPtr self,uint index,out IntPtr ptr);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Describe(IntPtr self,out Output desc);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Output {
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Device;
            public int Left,Top,Right,Bottom;
            public int Attached,Rotation;
            public IntPtr Monitor;
        }
        static Delegate Method(IntPtr obj,int slot,Type type) {
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size),type);
        }
        internal static string DuplicationSource(Rectangle bounds,int fps,bool pointer) {
            Guid iid=new Guid("770AAE78-F26F-4DBA-A829-253C83D1B387");
            IntPtr factory=IntPtr.Zero,adapter=IntPtr.Zero;
            try {
                if(CreateDXGIFactory1(ref iid,out factory)<0 || factory==IntPtr.Zero)return null;
                if(((GetAt)Method(factory,12,typeof(GetAt)))(factory,0,out adapter)<0 || adapter==IntPtr.Zero)return null;
                var getOutput=(GetAt)Method(adapter,7,typeof(GetAt));
                for(uint index=0;index<64;index++) {
                    IntPtr output;
                    if(getOutput(adapter,index,out output)<0 || output==IntPtr.Zero)break;
                    try {
                        Output d;
                        if(((Describe)Method(output,7,typeof(Describe)))(output,out d)<0)continue;
                        Rectangle rect=Rectangle.FromLTRB(d.Left,d.Top,d.Right,d.Bottom);
                        if(d.Attached!=0 && d.Rotation<=1 && rect.Contains(bounds) && bounds.Width>=2 && bounds.Height>=2)
                            return "-thread_queue_size 8 -probesize 32 -analyzeduration 0 -f lavfi -use_wallclock_as_timestamps 1 -i ddagrab=output_idx="+index+
                                ":draw_mouse="+(pointer?1:0)+":framerate="+fps+":video_size="+bounds.Width+"x"+bounds.Height+
                                ":offset_x="+(bounds.Left-rect.Left)+":offset_y="+(bounds.Top-rect.Top)+",hwdownload,format=bgra";
                    } finally {Marshal.Release(output);}
                }
            } catch(DllNotFoundException){} catch(EntryPointNotFoundException){} finally {
                if(adapter!=IntPtr.Zero)Marshal.Release(adapter);
                if(factory!=IntPtr.Zero)Marshal.Release(factory);
            }
            return null;
        }
    }
}
