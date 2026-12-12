using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using F=System.Windows.Forms;

internal static class VerifySettingsWindow
{
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint state);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    static void Check(bool b,string detail){if(!b)throw new InvalidOperationException(detail);}
    static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject {
        if(root is T)yield return (T)root;
        foreach(var c in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach(var item in Find<T>(c))yield return item;
    }
    static Button ByName(Window w,string name){return Find<Button>(w).Single(b=>b.Name==name);}
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));}
    static int Hit(IntPtr hwnd,FrameworkElement control,double x,double y){
        var point=control.PointToScreen(new Point(x,y));uint coords=((uint)(int)Math.Round(point.X)&0xffffu)|(((uint)(int)Math.Round(point.Y)&0xffffu)<<16);
        return SendMessage(hwnd,0x84,IntPtr.Zero,new IntPtr(coords)).ToInt32();
    }
    static void PumpUntil(Func<bool> test,string message,int max=4000){
        var clock=Stopwatch.StartNew();while(!test() && clock.ElapsedMilliseconds<max){F.Application.DoEvents();Thread.Sleep(15);}Check(test(),message);
    }
    static void SaveWindow(Window window,string file){
        var transform=PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice;
        var img=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth*transform.M11),(int)Math.Ceiling(window.ActualHeight*transform.M22),96*transform.M11,96*transform.M22,PixelFormats.Pbgra32);
        img.Render(window);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
        using(var stream=System.IO.File.Create(file))png.Save(stream);
    }
    [STAThread]static int Main(string[] args){
        try{
            AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",args[1]);F.Application.EnableVisualStyles();
            var a=Assembly.LoadFrom(args[0]);var prefs=a.GetType("DogSC.PortPreferences",true);
            prefs.GetField("Dark",All).SetValue(null,false);prefs.GetField("English",All).SetValue(null,false);
            using(var owner=new F.Form{Text="DogSC QA settings owner",Width=350,Height=170,ShowInTaskbar=false})
            using(var watchdog=new System.Threading.Timer(delegate{Environment.Exit(124);},null,25000,Timeout.Infinite)){
                owner.Show();var driver=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(110)};
                Exception fail=null;int stage=0;bool seen=false,saved=false;
                Window sheet=null;
                driver.Tick+=delegate{
                    driver.Stop();
                    try{
                        sheet=PresentationSource.CurrentSources.OfType<HwndSource>().Select(src=>src.RootVisual as Window).FirstOrDefault(w=>w!=null && w.GetType().Name=="MacSettings");
                        if(sheet==null){driver.Start();return;}
                        IntPtr hwnd=new WindowInteropHelper(sheet).Handle;
                        if(stage==0){
                            Check(!IsWindowEnabled(owner.Handle) && GetWindow(hwnd,4)==owner.Handle,"Unexpected modal owner");
                            Check(sheet.ShowInTaskbar && (GetWindowLong(hwnd,-20)&0x40000)!=0 && (GetWindowLong(hwnd,-20)&0x80)==0,"No Windows taskbar registration");
                            var min=ByName(sheet,"SettingsMinimize");var close=ByName(sheet,"SettingsClose");
                            Check(AutomationProperties.GetName(min)=="最小化" && AutomationProperties.GetName(close)=="关闭","Caption accessibility names");
                            Check(min.ActualWidth>=44 && close.ActualWidth>=44 && close.TranslatePoint(new Point(0,0),sheet).X>sheet.ActualWidth-50,"Caption hit areas or placement");
                            Check(Hit(hwnd,min,21,14)==1 && Hit(hwnd,close,21,14)==1 && Hit(hwnd,sheet,sheet.ActualWidth/2,12)==2,"Native caption and client hit testing");
                            Check(close.Template.Triggers.OfType<Trigger>().Any(t=>t.Property==UIElement.IsMouseOverProperty && t.Setters.OfType<Setter>().Any(s=>s.Property==Control.BackgroundProperty && s.Value.ToString()=="#FFC42B1C")),"Close hover missing Windows red");
                            Check(Find<System.Windows.Shapes.Ellipse>(sheet).Count()==0,"Legacy traffic-light buttons remain");
                            if(args.Length>2)SaveWindow(sheet,args[2]);
                            Click(min);PumpUntil(()=>IsIconic(hwnd),"Minimize did not reach Windows");
                            PostMessage(hwnd,0x112,new IntPtr(0xf120),IntPtr.Zero);
                            PumpUntil(()=>!IsIconic(hwnd) && sheet.WindowState==WindowState.Normal,"Taskbar restore command failed");
                            Check(!IsWindowEnabled(owner.Handle),"Minimizing released the modal owner");
                            var initial=((SolidColorBrush)ByName(sheet,"SettingsClose").Foreground).Color;
                            prefs.GetField("Dark",All).SetValue(null,true);sheet.GetType().GetMethod("Build",All).Invoke(sheet,null);sheet.UpdateLayout();
                            Check(((SolidColorBrush)ByName(sheet,"SettingsClose").Foreground).Color!=initial,"Dark caption foreground did not change");
                            sheet.Width=510;sheet.Height=355;sheet.UpdateLayout();
                            Click(ByName(sheet,"SettingsPage4"));sheet.UpdateLayout();
                            Check(Find<ScrollViewer>(sheet).Any(v=>v.ScrollableHeight>20),"Small-screen preferences could not scroll");
                            var ai=ByName(sheet,"SettingsPage3");Check(ai.ActualHeight>=40 && AutomationProperties.GetName(ai)=="AI","Small-screen AI navigation lost hit target");
                            Click(ai);sheet.UpdateLayout();
                            var configure=Find<Button>(sheet).Single(b=>Equals(b.Content,"配置连接"));
                            Check(configure.ActualHeight>=35,"Small AI control");
                            stage=1;driver.Start();Click(configure);Check(seen,"AI settings not opened");
                            Check(IsWindowEnabled(hwnd) && sheet.IsVisible && !IsWindowEnabled(owner.Handle),"Settings did not regain modality after child dialog");
                            saved=true;Click(ByName(sheet,"SettingsClose"));
                        }else{
                            var cfg=F.Application.OpenForms.Cast<F.Form>().FirstOrDefault(f=>f.GetType().Name=="AssistantActions"&&f.Visible);
                            if(cfg==null){driver.Start();return;}
                            Check(GetWindow(cfg.Handle,4)==hwnd,"AI form missing settings owner");seen=true;cfg.Close();
                        }
                    }catch(Exception ex){
                        fail=ex;var child=F.Application.OpenForms.Cast<F.Form>().FirstOrDefault(f=>f.GetType().Name=="AssistantActions");
                        if(child!=null)child.Close();if(sheet!=null)sheet.Close();
                    }
                };
                driver.Start();prefs.GetMethod("ShowSettings",All).Invoke(null,new object[]{owner});driver.Stop();
                if(fail!=null)throw fail;
                Check(saved && seen && IsWindowEnabled(owner.Handle),"Owner was not restored after closing settings");
                owner.Close();
            }
            Console.WriteLine("PASS actual owned settings: two Windows caption buttons, native drag/hit testing, taskbar minimize/restore, dark and narrow layout, AI configuration round trip, owner restored.");return 0;
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());return 1;}
    }
}
