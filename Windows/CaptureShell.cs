using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DogSC
{
    internal sealed class CaptureShell : IDisposable {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string klass,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int max);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int how);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        readonly List<IntPtr> windows=new List<IntPtr>();
        EventWaitHandle done;
        static bool IsShellSurface(IntPtr h){
            uint owner,shell;CaptureNative.GetWindowThreadProcessId(h,out owner);CaptureNative.GetWindowThreadProcessId(GetShellWindow(),out shell);
            if(owner==0 || owner!=shell)return false;var b=new StringBuilder(80);GetClassName(h,b,b.Capacity);string name=b.ToString();
            if(name=="Shell_TrayWnd" || name=="Shell_SecondaryTrayWnd")return true;
            return name=="SysListView32" && Desktops().Contains(h);
        }
        static List<IntPtr> Desktops(){
            var list=new List<IntPtr>();CaptureNative.EnumWindows(delegate(IntPtr h,IntPtr unused){
                var view=FindWindowEx(h,IntPtr.Zero,"SHELLDLL_DefView",null);
                if(view!=IntPtr.Zero){var icons=FindWindowEx(view,IntPtr.Zero,"SysListView32",null);if(icons!=IntPtr.Zero)list.Add(icons);}return true;},IntPtr.Zero);return list;
        }
        internal void Begin(bool icons,bool bars){
            if(icons)windows.AddRange(Desktops().Where(CaptureNative.IsWindowVisible));
            if(bars)foreach(string klass in new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd"}){
                IntPtr h=IntPtr.Zero;while((h=FindWindowEx(IntPtr.Zero,h,klass,null))!=IntPtr.Zero)if(CaptureNative.IsWindowVisible(h))windows.Add(h);}
            windows.RemoveAll(h=>!IsShellSurface(h));if(windows.Count==0)return;
            string name=@"Local\DogSC-shell-"+Guid.NewGuid().ToString("N");done=new EventWaitHandle(false,EventResetMode.ManualReset,name);
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,name+"-ready"))
            using(var own=Process.GetCurrentProcess())
            using(var guard=Process.Start(new ProcessStartInfo(own.MainModule.FileName,"--capture-shell-restore "+own.Id+" "+name+" "+String.Join(",",windows.Select(h=>h.ToInt64().ToString()))) {UseShellExecute=false,CreateNoWindow=true})){
                if(!ready.WaitOne(3000))throw new InvalidOperationException("无法启动桌面恢复保护。");
                foreach(var h in windows)ShowWindowAsync(h,0);
            }
        }
        public static int RestoreAfterExit(string[] args){
            int pid;if(args.Length!=4 || !int.TryParse(args[1],out pid) || !System.Text.RegularExpressions.Regex.IsMatch(args[2],@"^Local\\DogSC-shell-[0-9a-f]{32}$"))return 2;
            var handles=new List<IntPtr>();
            foreach(string raw in args[3].Split(',')){long h;if(!long.TryParse(raw,out h)||handles.Count>=64)return 2;handles.Add(new IntPtr(h));}
            try{
                using(var parent=Process.GetProcessById(pid))using(var own=Process.GetCurrentProcess()){
                    if(!String.Equals(parent.MainModule.FileName,own.MainModule.FileName,StringComparison.OrdinalIgnoreCase))return 2;
                    using(var ready=EventWaitHandle.OpenExisting(args[2]+"-ready"))
                    using(var stop=EventWaitHandle.OpenExisting(args[2])){ready.Set();while(!stop.WaitOne(300) && !parent.HasExited){}}
                }
            }catch(ArgumentException){}catch(WaitHandleCannotBeOpenedException){return 2;}
            foreach(var h in handles)if(IsShellSurface(h))ShowWindowAsync(h,4);return 0;
        }
        public void Dispose(){foreach(var h in windows)if(IsShellSurface(h))ShowWindowAsync(h,4);windows.Clear();if(done!=null){done.Set();done.Dispose();done=null;}}
    }
}
