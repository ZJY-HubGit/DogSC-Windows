using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class VerifyTrackMenu
{
    const BindingFlags all=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr hwnd,IntPtr hdc,uint flags);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr hwnd,int flag);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr GetFocus();
    [DllImport("user32.dll")]static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll",EntryPoint="LoadCursorW")]static extern IntPtr LoadCursor(IntPtr module,IntPtr id);
    [StructLayout(LayoutKind.Sequential)]struct CursorInfo{public int Size,Flags;public IntPtr Handle;public Point Point;}
    static void Pump(int ms){var watch=Stopwatch.StartNew();do{Application.DoEvents();Thread.Sleep(8);}while(watch.ElapsedMilliseconds<ms);}
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    static T Field<T>(object target,string field){return (T)target.GetType().GetField(field,all).GetValue(target);}
    static object Call(object target,string name,params object[] args){return target.GetType().GetMethod(name,all).Invoke(target,args);}
    static void Set(object target,string name,object value){target.GetType().GetField(name,all).SetValue(target,value);}
    static IEnumerable<Control> Children(Control root){foreach(Control child in root.Controls){yield return child;foreach(var item in Children(child))yield return item;}}
    static IntPtr XY(Point p){return new IntPtr(unchecked((p.X&65535)|((p.Y&65535)<<16)));}
    static Form Popup(Form owner){return owner.OwnedForms.FirstOrDefault(f=>f.Name=="TrackActionsMenu" && f.Visible && !f.IsDisposed);}
    static Form OpenMouse(Form owner,Control timeline,Point client){
        Check(timeline.ClientRectangle.Contains(client),"Right click missed test timeline");
        var pt=XY(client);SendMessage(timeline.Handle,0x204,new IntPtr(2),pt);SendMessage(timeline.Handle,0x205,IntPtr.Zero,pt);
        Pump(100);
        if(Popup(owner)==null){
            // WM_CONTEXTMENU is the Windows notification for a completed right click.
            SendMessage(timeline.Handle,0x7b,timeline.Handle,XY(timeline.PointToScreen(client)));Pump(100);
        }
        var menu=Popup(owner);Check(menu!=null,"The right-click menu did not appear");
        Check(menu.AccessibleName=="片段操作" && menu.Owner==owner,"Incorrect menu owner or accessible title");return menu;
    }
    static void Key(Form menu,Keys key){
        Control focus=Children(menu).FirstOrDefault(c=>c.Focused)??menu;
        PostMessage(focus.Handle,0x100,(IntPtr)key,(IntPtr)1);
        PostMessage(focus.Handle,0x101,(IntPtr)key,(IntPtr)1);Pump(100);
    }
    static void CloseWithEscape(Form menu){
        Key(menu,Keys.Escape);
        Check(menu.IsDisposed || !menu.Visible,"Escape did not dismiss menu");
    }
    static void ArrowAt(Form menu,Button row){
        var old=Cursor.Position;var hover=row.PointToScreen(new Point(row.Width/2,row.Height/2));
        Check(GetAncestor(WindowFromPoint(hover),2)==menu.Handle,"Hover target is outside test popup");
        try{
            Cursor.Position=hover;var ci=new CursorInfo{Size=Marshal.SizeOf(typeof(CursorInfo))};
            var expected=LoadCursor(IntPtr.Zero,new IntPtr(32512));bool matched=false;var timer=Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<1000 && !matched){Pump(35);matched=GetCursorInfo(ref ci) && ci.Handle==expected && WindowFromPoint(Cursor.Position)==row.Handle;}
            Check(matched,"Menu row cursor expected "+expected+" got "+ci.Handle+" at "+Cursor.Position+", row at "+hover);
        }finally{if(Cursor.Position==hover)Cursor.Position=old;}
    }
    static Button Row(Form menu,string label){return Children(menu).OfType<Button>().Single(b=>b.AccessibleName==label);}
    static void Activate(Button choice){
        Check(choice.Enabled && choice.Visible,"Inactive action "+choice.AccessibleName);
        var panel=choice.Parent as ScrollableControl;if(panel!=null)panel.ScrollControlIntoView(choice);
        SendMessage(choice.Handle,0x00F5,IntPtr.Zero,IntPtr.Zero);Pump(110);
    }
    static Bitmap WindowBitmap(Form form){
        var image=new Bitmap(form.ClientSize.Width,form.ClientSize.Height,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(image)){var hdc=g.GetHdc();try{Check(PrintWindow(form.Handle,hdc,3),"Unable to capture test window");}finally{g.ReleaseHdc(hdc);}}
        return image;
    }
    static void Screenshot(Form editor,Form menu,string dir,string theme){
        if(String.IsNullOrEmpty(dir))return;Directory.CreateDirectory(dir);
        using(var whole=WindowBitmap(editor))using(var popup=WindowBitmap(menu)){
            var lightness=new List<float>();
            for(int y=12;y<popup.Height-12;y+=11)for(int x=12;x<popup.Width-12;x+=11)lightness.Add(popup.GetPixel(x,y).GetBrightness());
            lightness.Sort();float middle=lightness[lightness.Count/2];
            Check(theme=="dark"?middle>.035f && middle<.5f:middle>.55f,"Popup screenshot color does not match "+theme+" theme");
            popup.Save(Path.Combine(dir,theme+"-menu.png"),ImageFormat.Png);
            using(var g=Graphics.FromImage(whole)){
                Point local=editor.PointToClient(menu.PointToScreen(Point.Empty));g.TranslateTransform(local.X,local.Y);
                if(menu.Region!=null)g.SetClip(menu.Region,CombineMode.Intersect);g.DrawImageUnscaled(popup,0,0);
            }
            whole.Save(Path.Combine(dir,theme+"-editor.png"),ImageFormat.Png);
        }
    }
    static Form ByKeyboard(Form owner,Control timeline){
        timeline.Focus();SendMessage(timeline.Handle,0x7b,timeline.Handle,new IntPtr(-1));Pump(90);
        var p=Popup(owner);Check(p!=null,"Keyboard context menu did not open");return p;
    }
    static Form ByShiftF10(Form owner,Control timeline){
        owner.Activate();timeline.Focus();Pump(40);
        Check(GetForegroundWindow()==owner.Handle && GetFocus()==timeline.Handle,"Actual shortcut requires the test timeline to have focus");
        SendKeys.SendWait("+{F10}");Pump(120);var menu=Popup(owner);
        Check(menu!=null,"Shift+F10 did not open the track menu in the focused editor");return menu;
    }
    static object Fixture(Assembly app,string movie,string file){
        var p=Activator.CreateInstance(app.GetType("DogSC.EditorProject"));var clips=Field<IList>(p,"Clips");
        foreach(var pair in new[]{new[]{0d,2d},new[]{2d,5d},new[]{5d,7d}}){
            var c=Activator.CreateInstance(app.GetType("DogSC.EditorClip"));Set(c,"File",movie);Set(c,"Start",pair[0]);Set(c,"End",pair[1]);clips.Add(c);
        }
        var effects=Field<object>(p,"Effects");effects.GetType().GetProperty("Padding").SetValue(effects,8d,null);
        effects.GetType().GetProperty("PatternId").SetValue(effects,"obsidianGrid",null);
        effects.GetType().GetProperty("Radius").SetValue(effects,18,null);Call(p,"Save",file);return p;
    }
    [STAThread]static int Main(string[] args){
        try{
            string appPath=Path.GetFullPath(args[0]),dir=Path.GetFullPath(args[1]),movie=Path.GetFullPath(args[2]),theme=args[3];
            string artwork=args.Length>4?Path.GetFullPath(args[4]):null;
            AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",dir);Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs e){if(e.ExceptionObject is Exception)Report((Exception)e.ExceptionObject);};
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            var app=Assembly.LoadFrom(appPath);var prefs=app.GetType("DogSC.PortPreferences");prefs.GetField("Dark",all).SetValue(null,theme=="dark");prefs.GetField("English",all).SetValue(null,false);
            var p=Fixture(app,movie,Path.Combine(dir,"轨道菜单测试.dogscwin"));
            using(var f=(Form)Activator.CreateInstance(app.GetType("DogSC.EditorForm"),new[]{p})){
                Exception issue=null;
                f.Shown+=delegate{f.BeginInvoke((Action)delegate{try{
                f.WindowState=FormWindowState.Maximized;Pump(850);
                var t=Field<Control>(f,"timeline");float scale=Field<float>(t,"scale");int y=(int)(58*scale);
                var clock=Stopwatch.StartNew();while(Field<IDictionary>(t,"images").Values.OfType<Bitmap>().Count()<3 && clock.ElapsedMilliseconds<12000)Pump(80);
                Check(Field<IDictionary>(t,"images").Values.OfType<Bitmap>().Count()>=3,"Synthetic timeline thumbnails unavailable");
                Point second=new Point((int)(float)Call(t,"Pixel",3.9),y);var menu=OpenMouse(f,t,second);uint dpi=GetDpiForWindow(menu.Handle);
                Check(Field<int>(f,"selected")==1,"Right click did not select the second clip");
                var rows=Children(menu).OfType<Button>().Where(b=>b.Visible).ToList();Check(rows.Count>6 && rows.All(b=>b.GetType().Name=="CaptureChoice"),"Unexpected timeline menu rows");
                Check(Field<bool>(menu,"Dark")== (theme=="dark") && rows.All(b=>Field<bool>(b,"Dark")== (theme=="dark")),"Popup theme differs from editor theme");
                var area=Screen.FromControl(menu).WorkingArea;Check(area.Contains(menu.Bounds),"Menu outside working area "+menu.Bounds);
                Check(rows.All(b=>b.Width>=110*dpi/96 && b.Height>=20*dpi/96),"Menu actions too small at "+dpi+" DPI");
                Check(!Row(menu,"撤销").Enabled && !Row(menu,"重做").Enabled && !Row(menu,"查看时间标记…").Enabled,"Unavailable actions incorrectly enabled");
                Check(Row(menu,"从播放头分割").Enabled && rows.All(b=>b.AccessibleRole==AccessibleRole.MenuItem),"Enabled split or accessibility role missing");
                var original=(string)Call(Field<object>(f,"project"),"Serialize");var selected=Row(menu,"复制片段");
                Check(Field<string>(selected,"Shortcut").Contains("D"),"Missing duplicate keyboard shortcut");
                Console.WriteLine(theme+" capturing "+dpi+" DPI");Screenshot(f,menu,artwork,theme);ArrowAt(menu,selected);Activate(selected);Check(Popup(f)==null,"Command left popup open");
                var clips=Field<IList>(Field<object>(f,"project"),"Clips");
                Check(clips.Count==4 && Field<double>(clips[2],"Start")==2 && Field<double>(clips[2],"End")==5,"Duplicated another clip");
                menu=ByShiftF10(f,t);Key(menu,Keys.Home);Check(Row(menu,"撤销").Focused,"Home did not focus Undo");
                var next=Children(menu).OfType<Button>().Where(b=>b.Enabled && b.Visible).Skip(1).First();
                Key(menu,Keys.Down);Check(next.Focused && !Row(menu,"重做").Enabled,"Down did not skip disabled commands; expected "+next.AccessibleName);
                Key(menu,Keys.Up);Check(Row(menu,"撤销").Focused,"Up did not return to Undo");
                Key(menu,Keys.Enter);Check((string)Call(Field<object>(f,"project"),"Serialize")==original,"Enter on menu Undo did not restore the original project");
                var more=Children(f).OfType<Button>().Single(b=>b.AccessibleName=="片段操作");Activate(more);menu=Popup(f);Check(menu!=null,"Toolbar arrow did not reuse menu");
                Check(Row(menu,"重做").Enabled,"Redo unavailable after undo");var wave=Row(menu,"时间线显示波形");bool initialWave=Field<bool>(wave,"Selected");
                Activate(wave);menu=ByKeyboard(f,t);Check(Field<bool>(Row(menu,"时间线显示波形"),"Selected")!=initialWave,"Waveform did not toggle");
                Activate(Row(menu,"时间线显示波形"));menu=ByKeyboard(f,t);
                // Exercise real keyboard scrolling with a constrained popup viewport without altering display settings.
                var scroller=Children(menu).OfType<FlowLayoutPanel>().Single();
                menu.ClientSize=new Size(menu.ClientSize.Width,Math.Max(170,(int)(200*dpi/96)));Pump(60);
                Key(menu,Keys.End);Check(Row(menu,"重新定位素材…").Focused && scroller.AutoScrollPosition.Y<0,"End did not scroll to and focus last action");
                Key(menu,Keys.Home);var first=Row(menu,"重做");
                var clipBounds=scroller.RectangleToScreen(scroller.ClientRectangle);var firstBounds=first.RectangleToScreen(first.ClientRectangle);
                Check(first.Focused && firstBounds.Top>=clipBounds.Top && firstBounds.Bottom<=clipBounds.Bottom,
                    "Home did not reveal first available action; focused "+(menu.ActiveControl==null?"":menu.ActiveControl.AccessibleName)+", row "+firstBounds+", viewport "+clipBounds);CloseWithEscape(menu);
                var edge=new Point(t.ClientSize.Width-4,y);menu=OpenMouse(f,t,edge);Check(Screen.FromControl(menu).WorkingArea.Contains(menu.Bounds),"Menu clipped at monitor edge");
                var click=t.PointToScreen(edge);
                Check(click.X>=menu.Left-(int)dpi/8 && click.X<=menu.Right+(int)dpi/8,"Popup not horizontally anchored to right click");
                Check(Math.Min(Math.Abs(menu.Bottom-click.Y),Math.Abs(menu.Top-click.Y))<=dpi/5 || menu.Bounds.Contains(click),"Popup not vertically anchored to right click");
                Console.WriteLine("{0} {1} DPI, {2} actions, menu {3}x{4}, edge popup {5}; work area {6}",theme,dpi,rows.Count,menu.Width,menu.Height,menu.Bounds,area);
                CloseWithEscape(menu);Check(Popup(f)==null,"Orphan popup");
                }catch(Exception e){issue=e;}
                finally{Set(f,"savedState",Call(Field<object>(f,"project"),"Serialize"));f.Close();}
                });};
                Application.Run(f);if(issue!=null)throw issue;
            }
            Console.WriteLine("PASS context click selected second clip, duplicate, undo, keyboard entry, toolbar entry, Escape, monitor edge");return 0;
        }catch(Exception ex){Report(ex);return 1;}
    }
    static void Report(Exception ex){var e=ex.GetBaseException();Console.Error.WriteLine(e.GetType().FullName+" "+e.Message);try{Console.Error.WriteLine(e.StackTrace);}catch(Exception){}}
}
