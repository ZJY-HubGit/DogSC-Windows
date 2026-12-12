using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Automation;
using Forms=System.Windows.Forms;

namespace DogSC
{
    // Compile with the application sources, /main:DogSC.VerifyAssistantPanel, and the normal build references.
    internal static class VerifyAssistantPanel
    {
        const BindingFlags members=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static T Get<T>(object o,string n){return (T)o.GetType().GetField(n,members).GetValue(o);}
        static object Call(object o,string n,params object[] args){return o.GetType().GetMethod(n,members).Invoke(o,args);}
        static void Check(bool b,string s){if(!b)throw new Exception(s);}
        static IEnumerable<DependencyObject> Descendants(DependencyObject node){
            yield return node;foreach(object child in LogicalTreeHelper.GetChildren(node)){
                var visual=child as DependencyObject;if(visual!=null)foreach(var nested in Descendants(visual))yield return nested;
            }
        }
        static Button ActionButton(StackPanel view,string name){return Descendants(view).OfType<Button>().First(b=>AutomationProperties.GetName(b)==name);}
        static bool HasText(StackPanel view,string text){return Descendants(view).OfType<TextBlock>().Any(b=>b.Text==text);}
        [DllImport("user32.dll")]static extern IntPtr GetLastActivePopup(IntPtr owner);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wparam,IntPtr lparam);
        static void Confirm(EditorAssistantPanel panel,Forms.Form window,object turn,bool undo,bool ok){
            bool clicked=false;IntPtr owner=window.Handle;
            using(var timer=new Forms.Timer{Interval=75}){
                timer.Tick+=delegate{
                    IntPtr popup=GetLastActivePopup(owner);uint pid;
                    if(popup==IntPtr.Zero || popup==owner || GetWindowThreadProcessId(popup,out pid)==0 || pid!=Process.GetCurrentProcess().Id)return;
                    clicked=PostMessage(popup,0x111,new IntPtr(ok?1:2),IntPtr.Zero);if(clicked)timer.Stop();
                };
                timer.Start();Call(panel,"Commit",turn,undo);Check(clicked,"Confirmation dialog was not shown");
            }
        }
        static EditorProject Project(string file,string location){var p=new EditorProject{Location=location};p.Clips.Add(new EditorClip{File=file,End=3});return p;}
        static void Wait(Func<bool> ready){var sw=Stopwatch.StartNew();while(!ready() && sw.ElapsedMilliseconds<20000){Forms.Application.DoEvents();Thread.Sleep(8);}Check(ready(),"Timelimit");}
        static void Write(Stream s,string text){var b=Encoding.UTF8.GetBytes(text);s.Write(b,0,b.Length);s.Flush();}
        static string ReadPrompt(NetworkStream stream){
            string header="";while(!header.EndsWith("\r\n\r\n")){int b=stream.ReadByte();if(b<0||header.Length>8192)throw new Exception("Header");header+=(char)b;}
            if(header.IndexOf("100-continue",StringComparison.OrdinalIgnoreCase)>=0)Write(stream,"HTTP/1.1 100 Continue\r\n\r\n");
            Check(!header.Contains("Authorization:"),"Fixture forwarded a secret");
            int length=Int32.Parse(header.Split('\n').First(l=>l.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Split(':')[1].Trim());
            var body=new byte[length];int n=0;while(n<length){int read=stream.Read(body,n,length-n);if(read==0)throw new EndOfStreamException();n+=read;}
            var data=(Dictionary<string,object>)Json.Codec.DeserializeObject(Encoding.UTF8.GetString(body));return data.Rows("messages").First().Str("content");
        }
        static string Serve(TcpListener server,string reply){
            using(var peer=server.AcceptTcpClient())using(var stream=peer.GetStream()){
                stream.ReadTimeout=10000;string prompt=ReadPrompt(stream);
                string body=Json.Codec.Serialize(new{choices=new[]{new{message=new{role="assistant",content=reply}}}});
                Write(stream,"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "+Encoding.UTF8.GetByteCount(body)+"\r\nConnection: close\r\n\r\n"+body);
                return prompt;
            }
        }
        static string Send(EditorAssistantPanel panel,TcpListener server,string text,string reply){
            var remote=Task.Run(()=>Serve(server,reply));Get<TextBox>(panel,"input").Text=text;
            var task=(Task)Call(panel,"Send");Wait(()=>task.IsCompleted && remote.IsCompleted);task.GetAwaiter().GetResult();return remote.Result;
        }
        [STAThread]public static int Main(string[] args){
            string root=Path.Combine(Path.GetTempPath(),"dogsc-panel-qa-"+Guid.NewGuid().ToString("N"));
            try{
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                Directory.CreateDirectory(root);AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",root);
                Environment.SetEnvironmentVariable("OPENAI_API_KEY",null);Environment.SetEnvironmentVariable("OPENAI_BASE_URL",null);
                string sample=Path.GetFullPath(args[0]),path=Path.Combine(root,"sample.dogscwin");var current=Project(sample,path);
                var stack=new Stack<EditorProject>();int applyCount=0;
                Func<EditorProject> get=()=>current;
                Func<string,EditorProject,bool> apply=delegate(string expect,EditorProject next){if(current.Serialize()!=expect)return false;stack.Push(current);current=next;applyCount++;return true;};
                Func<string,string,bool> undo=delegate(string after,string before){if(current.Serialize()!=after || stack.Count==0 || stack.Peek().Serialize()!=before)return false;current=stack.Pop();return true;};
                var server=new TcpListener(IPAddress.Loopback,0);server.Start();
                try{
                    PortPreferences.ApiUrl="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/v1";PortPreferences.ApiModel="panel-test";PortPreferences.Provider=1;
                    string plan="{\"summary\":\"SPLIT_SUMMARY\",\"actions\":[{\"name\":\"timeline_split\",\"arguments\":{\"time\":1}}]}";
                    using(var form=new Forms.Form{Width=470,Height=570})using(var panel=new EditorAssistantPanel(get,apply,undo)){
                        form.Controls.Add(panel);form.Show();Forms.Application.DoEvents();
                        string summary="SPLIT_SUMMARY\r\n\r\n1. 正文中的编号不属于编辑步骤。"+String.Concat(Enumerable.Repeat("这是本轮调整的实际说明。",32));
                        string firstPlan=Json.Codec.Serialize(new{summary=summary,actions=new object[]{
                            new{name="timeline_split",arguments=new{time=1}},new{name="settings_set",arguments=new{radius=12}},
                            new{name="settings_set",arguments=new{padding=6}},new{name="settings_set",arguments=new{fps=60}},
                            new{name="settings_set",arguments=new{height=720}}}});
                        string first=Send(panel,server,"TEST_FIRST",firstPlan);Check(first.Contains("TEST_FIRST"),"Missing prompt");
                        object chat=Get<object>(panel,"chat");var turns=Get<IList>(chat,"Turns");var one=turns[0];
                        Check(Get<string>(one,"State")=="等待确认" && Get<string>(one,"Details").Contains("timeline_split") && current.Clips.Count==1,"Preview mutated live project");
                        var transcript=Get<StackPanel>(panel,"messages");
                        Check(Get<string>(one,"Summary")==summary && Get<int>(one,"StepCount")==5 && HasText(transcript,"操作计划") && HasText(transcript,"5 项") && !HasText(transcript,"本轮修改已应用"),"Structured preview or step count");
                        Check(Get<TextBlock>(panel,"hint").Text=="继续说…","Follow-up composer hint");
                        var fold=ActionButton(transcript,"展开或收起正文");Check(fold.Visibility==Visibility.Visible,"Long reply missing fold control");
                        fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(Get<bool>(one,"FullReply") && (string)fold.Content=="收起全文","Expand long reply");fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var details=ActionButton(transcript,"操作计划");details.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(Get<bool>(one,"Expanded"),"Expand steps");details.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        current.Markers.Add(2);Call(panel,"ApplyConfirmed",one,false);Check(applyCount==0 && current.Markers.Count==1,"Stale write");
                        current.Markers.Clear();Confirm(panel,form,one,false,false);Check(applyCount==0,"Declining confirmation applied edit");
                        Confirm(panel,form,one,false,true);Check(applyCount==1 && current.Clips.Count==2,"Apply");
                        Check(HasText(transcript,"操作记录") && HasText(transcript,"5 次") && HasText(transcript,"本轮修改已应用") && Descendants(transcript).OfType<Border>().Any(b=>b.BorderThickness.Left>0 && Descendants(b).OfType<TextBlock>().Any(t=>t.Text=="本轮修改已应用")),"Applied result card and operation count");
                        string follow=Send(panel,server,"TEST_SECOND",plan.Replace("SPLIT_SUMMARY","FOLLOWUP").Replace("\"time\":1","\"time\":0.5"));
                        Check(follow.Contains("TEST_FIRST") && follow.Contains("SPLIT_SUMMARY") && follow.Contains("已应用"),"Missing actual turn history");
                        object two=turns[1];Confirm(panel,form,two,false,true);Check(current.Clips.Count==3,"Second reviewed action");
                        Call(panel,"ApplyConfirmed",one,true);Check(current.Clips.Count==3,"Older undo crossed a later modification");
                        Confirm(panel,form,two,true,true);Check(current.Clips.Count==2,"Undo second round");
                        Confirm(panel,form,one,true,true);Check(current.Clips.Count==1 && Get<string>(one,"State")=="已撤销" && HasText(transcript,"已撤销这些修改"),"Undo");
                        Call(panel,"NewChat");Check(Get<IList>(Get<object>(panel,"chat"),"Turns").Count==0 && Get<IList>(panel,"history").Count==1,"History or new conversation");
                        Check(Get<TextBlock>(panel,"hint").Text=="描述你想要的修改…","New conversation hint");
                        string fresh=Send(panel,server,"TEST_FRESH",plan);Check(!fresh.Contains("TEST_FIRST"),"Conversation leakage");
                        var pending=Get<IList>(Get<object>(panel,"chat"),"Turns")[0];Check(Get<string>(pending,"State")=="等待确认","Fresh plan");
                        if(args.Length>1){panel.PerformLayout();Forms.Application.DoEvents();using(var b=new System.Drawing.Bitmap(form.ClientSize.Width,form.ClientSize.Height)){var pt=form.PointToScreen(System.Drawing.Point.Empty);using(var g=System.Drawing.Graphics.FromImage(b))g.CopyFromScreen(pt,System.Drawing.Point.Empty,b.Size);b.Save(Path.GetFullPath(args[1]));}}
                        form.Close();
                    }
                    using(var panel=new EditorAssistantPanel(get,apply,undo)){
                        Check(Get<IList>(panel,"history").Count==2,"Durable history");
                        var turn=Get<IList>(Get<object>(panel,"chat"),"Turns")[0];Call(panel,"ApplyConfirmed",turn,false);Check(current.Clips.Count==2,"Historical preview failed to validate/apply");
                        current=Project(sample,Path.Combine(root,"other.dogscwin"));panel.ProjectChanged();Check(Get<IList>(panel,"history").Count==0,"Cross-project history");
                        using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
                            var remote=Task.Run(delegate{using(var peer=server.AcceptTcpClient())using(var stream=peer.GetStream()){ReadPrompt(stream);entered.Set();release.Wait(4000);}});
                            Get<TextBox>(panel,"input").Text="CANCEL_ME";var running=(Task)Call(panel,"Send");Wait(()=>entered.IsSet);
                            var sendButton=Get<Button>(panel,"sendButton");sendButton.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                            Wait(()=>running.IsCompleted);release.Set();Wait(()=>remote.IsCompleted);
                            Check(Get<string>(Get<IList>(Get<object>(panel,"chat"),"Turns")[0],"State")=="已取消","Cancellation button did not abort the request");
                        }
                    }
                }finally{server.Stop();}
                Console.WriteLine("PASS embedded chat: real loopback, follow-up, native reject/confirm, stale guard, undo, new/restored/project-isolated history, cancellation");return 0;
            }catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);Console.Error.WriteLine(e.GetBaseException().StackTrace);return 1;}
            finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        }
    }
}
