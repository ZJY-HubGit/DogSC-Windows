using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class VerifyCaptureToolbar
{
    const BindingFlags All=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static;
    static readonly List<string> geometry=new List<string>();
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [StructLayout(LayoutKind.Sequential)] struct NativeRect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll",EntryPoint="SendMessageW")]static extern IntPtr SendMoving(IntPtr hwnd,int message,IntPtr wParam,ref NativeRect bounds);
    static T Field<T>(object o,string name){return (T)o.GetType().GetField(name,All).GetValue(o);}
    static void Set(object o,string name,object value){o.GetType().GetField(name,All).SetValue(o,value);}
    static void Call(object o,string name,params object[] args){o.GetType().GetMethod(name,All).Invoke(o,args);}
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static IEnumerable<Control> Children(Control root){foreach(Control c in root.Controls){yield return c;foreach(var x in Children(c))yield return x;}}
    static void Pump(){var timer=Stopwatch.StartNew();while(timer.ElapsedMilliseconds<95){Application.DoEvents();Thread.Sleep(5);}}
    static void Click(Form f,string id){((Button)Field<IDictionary>(f,"buttons")[id]).PerformClick();Pump();}
    static Form Pop(Form f){var p=Field<Form>(f,"pop");Check(p!=null&&p.Visible,"No popup");return p;}
    static Size Layout(Form f,string name,string expected,string folder) {
        Call(f,"SyncIsland");Pump();var buttons=Field<IDictionary>(f,"buttons");
        var keys=buttons.Keys.Cast<string>().Where(k=>((Control)buttons[k]).Visible).ToArray();
        Check(!keys.Except(expected.Split(' ')).Any() && !expected.Split(' ').Except(keys).Any(),"Wrong "+name+" buttons: "+String.Join(" ",keys));
        foreach(string k in keys){
            var b=(Control)buttons[k];Check(f.ClientRectangle.Contains(b.Bounds),"Button outside "+name+" toolbar: "+k);
            foreach(string other in keys)if(String.CompareOrdinal(k,other)<0){
                var overlap=Rectangle.Intersect(b.Bounds,((Control)buttons[other]).Bounds);
                if(overlap.Width>0 && overlap.Height>0)geometry.Add(name+" "+k+"/"+other+"="+overlap.Width+"x"+overlap.Height);
            }
        }
        Save(f,name,folder);Console.WriteLine("{0}={1}x{2}  {3}",name,f.ClientSize.Width,f.ClientSize.Height,String.Join(",",keys));return f.ClientSize;
    }
    static void Save(Form f,string name,string dir){if(String.IsNullOrEmpty(dir))return;
        using(var bmp=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)){f.DrawToBitmap(bmp,new Rectangle(Point.Empty,f.ClientSize));bmp.Save(Path.Combine(dir,name+".png"),ImageFormat.Png);}}
    static void MainMenu(Form f,string folder){
        Click(f,"more");var p=Pop(f);var rows=Children(p).OfType<Button>().Where(b=>b.Visible && b.GetType().Name=="CaptureChoice").ToList();
        Check(rows.Count>4,"More popup lacks controls");Check(rows.All(b=>b.Width>100 && b.Height>20),"Menu hit target too small");
        Check(Screen.FromControl(p).WorkingArea.Contains(p.Bounds),"Popup extends off monitor");
        Save(p,"more",folder);
        Console.WriteLine("more={0}x{1}  row={2}x{3}  choices={4}",p.ClientSize.Width,p.ClientSize.Height,rows[0].Width,rows[0].Height,rows.Count);Call(f,"ClosePopup");
    }
    static Point Center(Rectangle bounds){return new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);}
    static void TopCenter(Form form,Screen screen,string phase){
        Rectangle area=screen.WorkingArea,bar=form.Bounds;
        int inset=(int)Math.Round(12*GetDpiForWindow(form.Handle)/96.0);
        Check(area.Contains(bar) && Math.Abs((bar.Left+bar.Right)-(area.Left+area.Right))<=2 &&
            Math.Abs(bar.Top-area.Top-inset)<=1,phase+" expected top center on "+screen.DeviceName+" ("+area+", inset "+inset+"), got "+bar);
        Console.WriteLine("PASS "+phase+": "+screen.DeviceName+" "+bar+" @"+GetDpiForWindow(form.Handle)+" DPI");
    }
    static void OwnedWindow(Type type,Screen monitor){
        using(var owner=new Form {StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(Center(monitor.WorkingArea),new Size(100,80))})
        using(var bar=(Form)Activator.CreateInstance(type)){
            owner.Show();Set(bar,"loading",true);
            Exception error=null;
            bar.Shown+=delegate{bar.BeginInvoke((Action)delegate{
                try{TopCenter(bar,monitor,"editor-owned launch");}catch(Exception e){error=e;}finally{bar.Close();}
            });};
            bar.ShowDialog(owner);if(error!=null)throw error;
        }
    }
    static Point MoveToolbar(Form bar,Control grip){
        Check(grip.Visible && grip.Enabled && grip.Cursor==Cursors.SizeAll,"Drag grip unavailable");
        var area=Screen.FromControl(bar).WorkingArea;
        var target=bar.Bounds;
        target.Offset(Math.Min(130,(area.Right-target.Right)/2),Math.Min(170,(area.Bottom-target.Bottom)/2));
        Check(target.Top>bar.Top && area.Contains(target),"No room for drag test");
        // Deliver the native move-loop messages to this HWND without clicking or moving the user's mouse.
        var bounds=new NativeRect{Left=target.Left,Top=target.Top,Right=target.Right,Bottom=target.Bottom};
        SendMessage(bar.Handle,0x0231,IntPtr.Zero,IntPtr.Zero); // WM_ENTERSIZEMOVE
        SendMoving(bar.Handle,0x0216,IntPtr.Zero,ref bounds); // WM_MOVING, screenspace RECT
        bar.SetBounds(bounds.Left,bounds.Top,bounds.Right-bounds.Left,bounds.Bottom-bounds.Top);
        SendMessage(bar.Handle,0x0232,IntPtr.Zero,IntPtr.Zero); // WM_EXITSIZEMOVE
        Pump();Check(bar.Bounds==target,"Toolbar did not retain its native move-loop location");
        return Center(target);
    }
    static void NearDraggedPosition(Form bar,Point center,string phase){
        var actual=Center(bar.Bounds);
        Check(Math.Abs(actual.X-center.X)<=2 && Math.Abs(actual.Y-center.Y)<=2,
            phase+" displaced dragged toolbar: expected center "+center+", actual "+actual);
        Console.WriteLine("PASS "+phase+": manually chosen center "+actual);
    }
    [STAThread] static int Main(string[] args){
        try{
            string app=Path.GetFullPath(args[0]),dir=Path.GetFullPath(args[1]),tag=args[2],screens=args.Length>3?args[3]:null;
            bool placement=tag.StartsWith("after",StringComparison.Ordinal),virtual96=tag=="after96";
            if(virtual96)SetThreadDpiAwarenessContext(new IntPtr(-1));
            AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",dir);
            if(!String.IsNullOrEmpty(screens))Directory.CreateDirectory(screens);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            var asm=Assembly.LoadFrom(app);var prefs=asm.GetType("DogSC.PortPreferences",true);
            prefs.GetField("RecordingFolder",All).SetValue(null,dir);prefs.GetField("Dark",All).SetValue(null,false);
            var t=asm.GetType("DogSC.CaptureForm",true);
            var initialScreen=Screen.FromPoint(Cursor.Position);
            var other=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName!=initialScreen.DeviceName);
            Console.WriteLine("Attached monitors="+Screen.AllScreens.Length);
            if(placement)OwnedWindow(t,other??initialScreen);
            using(var f=(Form)Activator.CreateInstance(t)){
                // The real window follows its normal UI lifecycle. Suppress device enumeration so no hardware is touched.
                Set(f,"loading",true);foreach(string e in new[]{"OpenRequested","PhoneRequested","SettingsRequested"})t.GetEvent(e).AddEventHandler(f,(Action)delegate{});
                initialScreen=Screen.FromPoint(Cursor.Position);f.Show();Pump();Set(f,"loading",false);
                Console.WriteLine("{0} DPI={1}",tag,GetDpiForWindow(f.Handle));
                if(placement)TopCenter(f,initialScreen,"standalone launch");
                Layout(f,"idle","mode mic camera sound more record grip",screens);
                var buttons=Field<IDictionary>(f,"buttons");
                var record=(Control)buttons["record"];Console.WriteLine("recordTarget={0}x{1}",record.Width,record.Height);Check(record.Enabled,"No-device recording mode disabled");
                var meter=Field<System.Windows.Forms.Timer>(f,"meterTick");var peak=Field<object>(f,"peakMeter");
                Check(peak==null && Field<ComboBox>(f,"mic").SelectedIndex==0,"Microphone was opened");
                Console.WriteLine("meterTickWhenOff="+meter.Enabled);
                if(placement)Check(!meter.Enabled,"Current release continues polling a disabled microphone");
                MainMenu(f,screens);
                foreach(string kind in new[]{"camera","mic"}){
                    Click(f,kind);var popup=Pop(f);Check(Children(popup).OfType<Button>().Any(b=>b.Text=="刷新设备"),"Missing no-device refresh for "+kind);
                    var toggle=Children(popup).OfType<Button>().First(b=>b.Text==(kind=="mic"?"麦克风":"摄像头"));toggle.PerformClick();Pump();
                    Check(Field<ComboBox>(f,kind).SelectedIndex==0 && Field<object>(f,"peakMeter")==null,"Absent device was activated");Call(f,"ClosePopup");
                }
                var main=Field<CheckBox>(f,"system");bool prior=main.Checked;
                Click(f,"sound");Children(Pop(f)).OfType<Button>().First(b=>b.Text=="系统声音").PerformClick();Pump();
                Check(main.Checked!=prior,"No-device system-audio toggle failed");Call(f,"ClosePopup");
                int initialWidth=f.Width;
                Click(f,"mode");Check(Field<ComboBox>(f,"mode").SelectedIndex==1,"Mode wheel click failed");
                if(placement){Check(initialWidth!=f.Width,"Mode switch did not change toolbar width");TopCenter(f,initialScreen,"mode width change");}
                Call(f,"RollMode",-1);
                var plan=Activator.CreateInstance(asm.GetType("DogSC.CapturePlan",true),true);
                var recordingScreen=other??initialScreen;Set(plan,"Bounds",recordingScreen.Bounds);
                var segment=Activator.CreateInstance(asm.GetType("DogSC.CaptureSegment",true),All,null,new[]{plan,(object)Path.Combine(dir,"empty-segment")},null);
                // Constructor allocates only the isolated, empty segment directory; never call Begin/Resume/Start.
                Set(f,"plan",plan);Set(f,"active",segment);
                try{
                    string controls="elapsed marker memo pause more stop grip";
                    Layout(f,"recording",controls,screens);Check(Field<string>(buttons["pause"],"Kind")=="pause","Wrong pause action");
                    if(placement)TopCenter(f,recordingScreen,"recording layout");
                    Click(f,"more");Check(Children(Pop(f)).OfType<Button>().Any(b=>b.Text=="结束录制"),"No active-recording finish action");Call(f,"ClosePopup");
                    Set(f,"active",null);Layout(f,"paused",controls,screens);Check(Field<string>(buttons["pause"],"Kind")=="play","Wrong resume action");
                    var center=placement?MoveToolbar(f,(Control)buttons["grip"]):Point.Empty;
                    Set(f,"busy",true);Layout(f,"ending","progress grip",screens);
                    if(placement)NearDraggedPosition(f,center,"narrower saving layout");
                    Set(f,"busy",false);Set(f,"saveFailed",true);Layout(f,"saveFailed","progress more grip",screens);
                    if(placement)NearDraggedPosition(f,center,"wider retry layout");
                }finally{Set(f,"plan",null);Set(f,"active",null);Set(f,"busy",false);Set(f,"saveFailed",false);((IDisposable)segment).Dispose();}
                Check(!Directory.EnumerateFiles(dir,"*",SearchOption.AllDirectories).Any(),"Capture test wrote a file to its recording folder");
                f.Close();
            }
            Check(geometry.Count==0,"Overlapping button hit areas: "+String.Join(", ",geometry));
            Console.WriteLine("PASS no-device mode, popup and sound controls; recording, pause and finish geometry; no media capture.");return 0;
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());return 1;}
    }
}
