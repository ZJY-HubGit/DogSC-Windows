using System;
using System.Collections;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Arguments: a built DogSC.exe and a review-artwork directory. All user32 operations target
// an editor created in this test process, or its directly owned confirmation dialog.
internal static class VerifyCaptionButtons
{
    const int LButtonDown=0x201,LButtonUp=0x202,ButtonClick=0xF5;
    delegate bool WindowVisitor(IntPtr handle,IntPtr state);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,WindowVisitor visitor,IntPtr state);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr handle,out uint pid);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr handle,int relation);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr handle,StringBuilder name,int capacity);
    [DllImport("user32.dll")]static extern IntPtr GetDlgItem(IntPtr handle,int id);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr handle,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr handle,int state);
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr handle,IntPtr dc,uint flags);
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static void Pump(int milliseconds){var timer=Stopwatch.StartNew();while(timer.ElapsedMilliseconds<milliseconds){Application.DoEvents();Thread.Sleep(10);}}
    static void Owned(IntPtr h){uint pid;GetWindowThreadProcessId(h,out pid);Check(pid==Process.GetCurrentProcess().Id,"Foreign window handle rejected");}
    static void Click(Control c){
        Check(c.Visible&&c.Enabled&&c.Width>=12&&c.Height>=12,"Caption control not available: "+c.Name);Owned(c.Handle);
        var point=new IntPtr((c.Height/2<<16)|(c.Width/2));SendMessage(c.Handle,LButtonDown,new IntPtr(1),point);SendMessage(c.Handle,LButtonUp,IntPtr.Zero,point);
    }
    static Control Find(Form form,string name){return form.Controls.Find(name,true).Single();}
    static void Screenshot(Control min,Control max,Control close,string file){
        Control bar=close.Parent;
        while(bar.Parent!=null && (!bar.Contains(min)||!bar.Contains(max)))bar=bar.Parent;
        Check(bar.Contains(min)&&bar.Contains(max)&&bar.Contains(close),"Caption controls do not share a bar");
        var rect=Rectangle.Union(bar.RectangleToClient(min.RectangleToScreen(min.ClientRectangle)),bar.RectangleToClient(close.RectangleToScreen(close.ClientRectangle)));
        rect.Inflate(4,5);rect.Intersect(bar.ClientRectangle);
        using(var img=new Bitmap(bar.Width,bar.Height)){
            bar.DrawToBitmap(img,new Rectangle(0,0,img.Width,img.Height));
            foreach(Control ctl in new[]{min,max,close}){
                var r=bar.RectangleToClient(ctl.RectangleToScreen(ctl.ClientRectangle));int lo=255,hi=0;
                for(int y=r.Top+2;y<r.Bottom-2;y++)for(int x=r.Left+2;x<r.Right-2;x++){
                    Color c=img.GetPixel(x,y);int light=(3*c.R+6*c.G+c.B)/10;lo=Math.Min(lo,light);hi=Math.Max(hi,light);}
                Check(hi-lo>25,ctl.Name+" glyph is indistinguishable from its background");
            }
            using(var crop=img.Clone(rect,PixelFormat.Format32bppArgb))crop.Save(file,ImageFormat.Png);
        }
    }
    static IntPtr UnsavedDialog(IntPtr owner){
        IntPtr found=IntPtr.Zero;
        EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr h,IntPtr state){
            var name=new StringBuilder(80);GetClassName(h,name,name.Capacity);
            if(name.ToString()=="#32770" && GetWindow(h,4)==owner && GetDlgItem(h,6)!=IntPtr.Zero && GetDlgItem(h,7)!=IntPtr.Zero){
                Owned(h);found=h;return false;}return true;
        },IntPtr.Zero);
        return found;
    }
    static void Guard(Form editor,object project,Control close){
        var marks=(IList)project.GetType().GetField("Markers").GetValue(project);
        marks.Add(.45);bool cancelled=false;IntPtr owner=editor.Handle;
        using(var timer=new System.Windows.Forms.Timer{Interval=40}){
            timer.Tick+=delegate{
                IntPtr dialog=UnsavedDialog(owner);if(dialog==IntPtr.Zero)return;
                IntPtr cancel=GetDlgItem(dialog,2);if(cancel==IntPtr.Zero)return;Owned(cancel);
                timer.Stop();cancelled=true;SendMessage(cancel,ButtonClick,IntPtr.Zero,IntPtr.Zero);
            };
            timer.Start();Click(close);timer.Stop();
        }
        Check(cancelled&&!editor.IsDisposed&&editor.Visible&&marks.Count==1,"Cancel in the unsaved-project guard did not preserve the editor and edit");
        marks.RemoveAt(0);
    }
    static void Run(string appPath,string artwork){
        string scratch=Path.Combine(Path.GetTempPath(),"DogSC-CaptionQA-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);Directory.CreateDirectory(artwork);
        try{
            string media=Path.Combine(scratch,"synthetic.mp4"),projectFile=Path.Combine(scratch,"synthetic.dogscwin");
            var si=new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(appPath),"ffmpeg.exe"),"-nostdin -v error -f lavfi -i gradients=s=640x360:r=12:c0=0x324a77:c1=0x00a698:c2=0x8bccbb:n=3:x0=0:y0=0:x1=640:y1=360 -t 1 -c:v libx264 -pix_fmt yuv420p \""+media+"\""){UseShellExecute=false,CreateNoWindow=true};
            using(var proc=Process.Start(si)){if(!proc.WaitForExit(10000)){proc.Kill();throw new TimeoutException("Fixture encoder timed out");}Check(proc.ExitCode==0,"Fixture encoding failed");}
            var app=Assembly.LoadFrom(appPath);var model=app.GetType("DogSC.EditorProject",true);object p=Activator.CreateInstance(model),clip=Activator.CreateInstance(app.GetType("DogSC.EditorClip",true));
            clip.GetType().GetField("File").SetValue(clip,media);clip.GetType().GetField("End").SetValue(clip,1.0);((IList)model.GetField("Clips").GetValue(p)).Add(clip);
            var effects=model.GetField("Effects").GetValue(p);effects.GetType().GetProperty("Padding").SetValue(effects,8.0,null);
            effects.GetType().GetProperty("Radius").SetValue(effects,14,null);effects.GetType().GetProperty("PatternId").SetValue(effects,"engineeringWhiteGrid",null);
            model.GetMethod("Save").Invoke(p,new object[]{projectFile});byte[] saved=File.ReadAllBytes(projectFile);
            using(var editor=(Form)Activator.CreateInstance(app.GetType("DogSC.EditorForm",true),new object[]{p})){
                editor.Show();Pump(340);Owned(editor.Handle);editor.WindowState=FormWindowState.Normal;Pump(150);
                var work=Screen.FromControl(editor).WorkingArea;int width=Math.Min(1050,Math.Min(work.Width-50,Math.Max(editor.MinimumSize.Width,work.Width-150)));
                int height=Math.Min(710,Math.Min(work.Height-40,Math.Max(editor.MinimumSize.Height,work.Height-110)));
                editor.Bounds=new Rectangle(work.Left+24,work.Top+20,width,height);Pump(140);Rectangle original=editor.Bounds;
                Control min=Find(editor,"CaptionMinimize"),max=Find(editor,"CaptionMaximize"),close=Find(editor,"CaptionClose");
                string maximizeLabel=max.AccessibleName,maximizeGlyph=max.Text;Check(!String.IsNullOrWhiteSpace(maximizeLabel),"Maximize accessible name missing");
                var a=min.RectangleToScreen(min.ClientRectangle);var b=max.RectangleToScreen(max.ClientRectangle);var c=close.RectangleToScreen(close.ClientRectangle);
                Check(a.Right<=b.Left && b.Right<=c.Left && Math.Abs(editor.Right-c.Right)<45,"Caption buttons misplaced at upper right");
                Screenshot(min,max,close,Path.Combine(artwork,"editor-caption-normal.png"));
                using(var whole=new Bitmap(editor.ClientSize.Width,editor.ClientSize.Height)){
                    using(var g=Graphics.FromImage(whole)){var dc=g.GetHdc();try{Check(PrintWindow(editor.Handle,dc,2),"Owned editor capture failed");}finally{g.ReleaseHdc(dc);}}
                    whole.Save(Path.Combine(artwork,"editor-caption-window.png"),ImageFormat.Png);}
                Click(min);Pump(100);Check(editor.WindowState==FormWindowState.Minimized,"Minimize failed");
                ShowWindow(editor.Handle,9);Pump(160);Check(editor.WindowState==FormWindowState.Normal&&editor.Bounds==original,"Restore from taskbar lost normal bounds");
                Click(max);Pump(150);Check(editor.WindowState==FormWindowState.Maximized&&editor.Bounds!=original,"Maximize failed");
                Console.WriteLine("Normal "+original+"; maximized "+editor.Bounds+"; work area "+Screen.FromControl(editor).WorkingArea);
                Check(editor.Bounds==Screen.FromControl(editor).WorkingArea,"Maximize covered the taskbar or left unused work area: "+editor.Bounds);
                Check(max.AccessibleName!=maximizeLabel&&max.Text!=maximizeGlyph,"Maximize did not present the restore action");
                Screenshot(min,max,close,Path.Combine(artwork,"editor-caption-maximized.png"));
                Click(max);Pump(140);Check(editor.WindowState==FormWindowState.Normal&&editor.Bounds==original,"Restore button lost normal bounds");
                Check(max.AccessibleName==maximizeLabel&&max.Text==maximizeGlyph,"Restore did not reset the maximize action");
                Guard(editor,p,close);
                bool closed=false;editor.FormClosed+=delegate{closed=true;};Click(close);Pump(100);
                Check(closed&&editor.IsDisposed,"Close failed on saved editor");Check(File.ReadAllBytes(projectFile).SequenceEqual(saved),"Project changed during window management");
            }
            Console.WriteLine("PASS minimize/taskbar restore, maximize/button restore with exact normal bounds, unsaved Cancel, saved Close, caption artwork");
        }finally{
            foreach(string name in new[]{"synthetic.mp4","synthetic.dogscwin"}){string f=Path.Combine(scratch,name);if(File.Exists(f))File.Delete(f);}
            if(Directory.GetFileSystemEntries(scratch).Length==0)Directory.Delete(scratch);
        }
    }
    [STAThread]static int Main(string[] args){
        try{
            if(args.Length==2){string appPath=Path.GetFullPath(args[0]),artwork=Path.GetFullPath(args[1]);
                var isolated=AppDomain.CreateDomain("DogSC-caption-test",null,new AppDomainSetup{ApplicationBase=Path.GetDirectoryName(appPath)});
                // WPF media starts native dispatcher threads which cannot safely be unloaded
                // in isolation. Close the complete test process after all handles and files close.
                int result=isolated.ExecuteAssembly(Assembly.GetExecutingAssembly().Location,new[]{"--owned",appPath,artwork});Environment.Exit(result);return result;
            }
            if(args.Length!=3||args[0]!="--owned")throw new ArgumentException("Usage: VerifyCaptionButtons.exe DogSC.exe ReviewArtworkDirectory");
            using(var timeout=new System.Threading.Timer(delegate{Environment.Exit(124);},null,25000,Timeout.Infinite)){
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Run(args[1],args[2]);return 0;
            }
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());return 1;}
    }
}
