using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Forms.Integration;
using F = System.Windows.Forms;
using D = System.Drawing;

// Run on an interactive Windows desktop. Only sample the cursor over owned windows.
internal static class VerifyHoverCursor
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int Arrow = 32512, Text = 32513, Cross = 32515;
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo
    {
        public int Size, Flags;
        public IntPtr Handle;
        public D.Point Position;
    }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(D.Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")] static extern IntPtr LoadCursor(IntPtr module, IntPtr resource);

    static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds) { F.Application.DoEvents(); Thread.Sleep(5); }
    }
    static void CheckAt(IntPtr window, D.Point point, int shape, string label)
    {
        var target = WindowFromPoint(point);
        if (GetAncestor(target, 2) != window) throw new Exception("Target is obscured: " + label);
        if (!SetCursorPos(point.X, point.Y)) throw new Exception("Could not position pointer: " + label);
        Pump(70);
        var actual = new CursorInfo { Size = Marshal.SizeOf(typeof(CursorInfo)) };
        var expected = LoadCursor(IntPtr.Zero, new IntPtr(shape));
        if (!GetCursorInfo(ref actual) || actual.Handle == IntPtr.Zero || expected == IntPtr.Zero ||
            WindowFromPoint(actual.Position) != target || actual.Handle != expected)
            throw new Exception(String.Format("{0}: expected system cursor {1:X}, got {2:X} at {3} (target {4})",
                label, expected.ToInt64(), actual.Handle.ToInt64(), actual.Position, point));
        Console.WriteLine("PASS {0} ({1} dpi), Windows cursor #{2}", label, GetDpiForWindow(window), shape);
    }
    static void Hover(F.Control control, string label, int shape = Arrow)
    {
        CheckAt(control.FindForm().Handle, control.PointToScreen(new D.Point(control.Width/2, control.Height/2)), shape, label);
    }
    static void Hover(FrameworkElement element, string label, int shape = Arrow)
    {
        var local = new System.Windows.Point(element.ActualWidth/2, element.ActualHeight/2);
        var screen = element.PointToScreen(local);
        var source = (HwndSource)PresentationSource.FromVisual(element);
        CheckAt(GetAncestor(source.Handle, 2), new D.Point((int)screen.X, (int)screen.Y), shape, label);
        if (!element.IsMouseOver) throw new Exception(label + " did not receive the real hover");
    }
    static IEnumerable<Button> Buttons(DependencyObject root)
    {
        var button = root as Button;
        if (button != null) yield return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var b in Buttons(VisualTreeHelper.GetChild(root, i))) yield return b;
    }
    static T Field<T>(object obj, string name) { return (T)obj.GetType().GetField(name, Instance).GetValue(obj); }
    static void Run(Assembly app)
    {
        var create = new Func<string,object[],object>((name,args) => Activator.CreateInstance(
            app.GetType("DogSC." + name, true), Instance, null, args, null));
        using (var bench = new F.Form { TopMost=true, StartPosition=F.FormStartPosition.CenterScreen })
        using (var recorderButton = (F.Button)create("CaptureIslandButton", new object[] {"mic","Microphone"}))
        {
            var reference = new F.Button { Text="Windows", Dock=F.DockStyle.Top, Height=60 };
            recorderButton.Dock=F.DockStyle.Bottom; recorderButton.Height=60;
            bench.Controls.Add(reference); bench.Controls.Add(recorderButton); bench.Show(); Pump(120);
            Hover(reference,"native button"); Hover(recorderButton,"recorder button");
            using(var popup=(F.Form)create("CapturePopover",new object[]{240,false,GetDpiForWindow(bench.Handle)/96f}))
            {
                var row=(F.Button)popup.GetType().GetMethod("Row",Instance).Invoke(popup,new object[]{"Option",(Action)delegate{},false,null,false,false});
                popup.GetType().GetMethod("ShowAt",Instance).Invoke(popup,new object[]{bench,recorderButton});Pump(80);
                Hover(row,"recorder options");
            }
        }
        var settings = (Window) create("MacSettings", new object[0]);
        try {
            settings.Topmost = true; settings.Show(); Pump(160);
            Hover(Buttons(settings).Single(b=>b.Name=="SettingsPage3"),"settings navigation");
            Hover(Buttons(settings).Single(b=>b.Name=="SettingsClose"),"settings caption");
        } finally { settings.Close(); }
        var project = create("EditorProject",new object[0]);
        using (var editor = (F.Form) create("EditorForm",new[]{project}))
        {
            editor.TopMost=true; editor.WindowState=F.FormWindowState.Maximized; editor.Show(); Pump(260);
            Hover(Field<F.Control>(editor,"assistantChip"),"editor toolbar");
            editor.GetType().GetMethod("OpenSidebar",Instance).Invoke(editor,new object[]{"ai"}); Pump(140);
            var panel=Field<F.Control>(editor,"assistantPanel");
            var sidebar=Field<F.Control>(editor,"sidebar");
            Hover(Buttons(Field<ElementHost>(sidebar,"tabsHost").Child).Single(b=>b.Name=="SidebarTab0"),"WPF sidebar tab");
            Hover(Field<Button>(panel,"modelButton"),"embedded AI button");
            Hover(Field<TextBox>(panel,"input"),"message text box",Text);
            var transport=Field<StackPanel>(editor,"transportItems");
            Hover(transport.Children.OfType<Border>().First(b=>b.IsVisible),"WPF transport button");
            var inspector=Field<F.Control>(editor,"inspector");
            if(inspector.Visible)
            {
                var face=Field<F.Control>(inspector,"face");
                float scale=Field<float>(inspector,"scale");
                CheckAt(editor.Handle,face.PointToScreen(new D.Point((int)(38*scale),(int)(18*scale))),Arrow,"inspector tab");
            }
            var timeline=Field<F.Control>(editor,"timeline");
            Hover(timeline,"timeline selection");
            var blade=timeline.GetType().GetProperty("BladeMode");
            blade.SetValue(timeline,true,null); Hover(timeline,"timeline blade",Cross);
            blade.SetValue(timeline,false,null); Hover(timeline,"timeline selection restored");
            var navigation=(F.Control)timeline.GetType().GetProperty("Navigation").GetValue(timeline,null);
            Hover(navigation,"timeline scroll bar");
        }
    }
    [STAThread] static int Main(string[] args)
    {
        if(args.Length==3 && args[2]=="--96dpi") SetThreadDpiAwarenessContext(new IntPtr(-1));
        var original = F.Cursor.Position;
        try {
            if(args.Length!=2 && !(args.Length==3 && args[2]=="--96dpi")) throw new ArgumentException("Usage: VerifyHoverCursor.exe DogSC.exe isolatedPreferencesDirectory [--96dpi]");
            AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",Path.GetFullPath(args[1]));
            F.Application.EnableVisualStyles();
            Run(Assembly.LoadFrom(Path.GetFullPath(args[0]))); return 0;
        } catch(Exception ex) {Console.Error.WriteLine(ex.GetBaseException()); return 1;}
        finally {SetCursorPos(original.X, original.Y);}
    }
}
