using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DogSC
{
    // Decode only realized asset cards. The Shell supplies cached Windows video/image thumbnails.
    internal sealed class SidebarThumbnails
    {
        [StructLayout(LayoutKind.Sequential)]struct NativeSize{internal int Width,Height;}
        [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IImageFactory{[PreserveSig]int GetImage(NativeSize size,uint flags,out IntPtr bitmap);}
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=true)]static extern int SHCreateItemFromParsingName(
            string path,IntPtr context,ref Guid id,[MarshalAs(UnmanagedType.Interface)]out IImageFactory factory);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr handle);
        readonly SemaphoreSlim slots=new SemaphoreSlim(2,2);
        readonly Dictionary<string,Task<BitmapSource>> cache=new Dictionary<string,Task<BitmapSource>>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<string> order=new Queue<string>();
        internal Task<BitmapSource> Get(string file){
            Task<BitmapSource> result;if(cache.TryGetValue(file,out result))return result;
            while(order.Count>=120)cache.Remove(order.Dequeue());
            result=Read(file);cache.Add(file,result);order.Enqueue(file);return result;
        }
        async Task<BitmapSource> Read(string path){
            await slots.WaitAsync().ConfigureAwait(false);
            try{return await Task.Run(delegate{
                if(!File.Exists(path))return null;
                Guid id=typeof(IImageFactory).GUID;IImageFactory factory=null;IntPtr handle=IntPtr.Zero;
                try{
                    if(SHCreateItemFromParsingName(path,IntPtr.Zero,ref id,out factory)<0 || factory==null)return null;
                    if(factory.GetImage(new NativeSize{Width=240,Height=160},8,out handle)<0 || handle==IntPtr.Zero)return null;
                    var bmp=Imaging.CreateBitmapSourceFromHBitmap(handle,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());bmp.Freeze();return bmp;
                }catch(COMException){return null;}catch(ArgumentException){return null;}catch(InvalidOperationException){return null;}
                finally{if(handle!=IntPtr.Zero)DeleteObject(handle);if(factory!=null)Marshal.FinalReleaseComObject(factory);}
            }).ConfigureAwait(false);}finally{slots.Release();}
        }
    }
}
