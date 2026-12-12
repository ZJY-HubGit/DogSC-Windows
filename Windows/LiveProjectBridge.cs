using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal sealed class LiveProjectBridge : IDisposable
    {
        readonly Form form;
        readonly Func<string> location;
        readonly Func<string,Map,Func<object>> prepare;
        readonly object gate=new object();
        NamedPipeServerStream server;
        EventWaitHandle available;
        string current;
        public LiveProjectBridge(Form form,Func<string> location,Func<string,Map,Func<object>> prepare)
        {this.form=form;this.location=location;this.prepare=prepare;}
        static string Name(string file)
        {
            using(var h=SHA256.Create())
                return "DogSC-Project-"+BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(WindowsIdentity.GetCurrent().User.Value+"|"+Path.GetFullPath(file).ToUpperInvariant()))).Replace("-","");
        }
        public void Update()
        {
            string file=location();
            lock(gate){
                if(String.Equals(current,file,StringComparison.OrdinalIgnoreCase)&&server!=null)return;
                ClosePipe();if(String.IsNullOrEmpty(file))return;
                var sec=new PipeSecurity();sec.SetAccessRuleProtection(true,false);
                sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
                sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
                try{server=new NamedPipeServerStream(Name(file),PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,sec);}
                catch(IOException){return;}
                available=new EventWaitHandle(true,EventResetMode.ManualReset,@"Local\"+Name(file));
                current=file;var listening=server;
                var t=new Thread(new ThreadStart(delegate { Serve(listening,file); }));t.IsBackground=true;t.Start();
            }
        }
        void Serve(NamedPipeServerStream pipe,string file)
        {
            while(true){
                try{
                    pipe.WaitForConnection();
                    var utf=new UTF8Encoding(false);
                    using(var r=new StreamReader(pipe,utf,false,4096,true))
                    using(var w=new StreamWriter(pipe,utf,4096,true){AutoFlush=true}){
                        string line=r.ReadLine();if(line!=null){
                            try{var q=Json.Codec.DeserializeObject(line) as Map;
                                var work=(Func<object>)form.Invoke((Func<Func<object>>)delegate{
                                    if(!String.Equals(location(),file,StringComparison.OrdinalIgnoreCase))throw new IOException("当前项目已更改。");
                                    return prepare(q.Str("name"),q.Obj("arguments")??new Map());
                                });
                                var result=work();
                                w.WriteLine(Json.Codec.Serialize(new {value=result}));
                            }catch(Exception e){w.WriteLine(Json.Codec.Serialize(new {error=e.GetBaseException().Message}));}
                        }
                    }
                } catch(ObjectDisposedException){return;}catch(IOException){}catch(InvalidOperationException){return;}
                finally {try{if(pipe.IsConnected)pipe.Disconnect();}catch(ObjectDisposedException){}catch(IOException){}catch(InvalidOperationException){}}
                lock(gate)if(server!=pipe)return;
            }
        }
        void ClosePipe(){current=null;if(server!=null){server.Dispose();server=null;}if(available!=null){available.Dispose();available=null;}}
        public void Dispose(){lock(gate)ClosePipe();}
        public static bool TryCall(string file,string n,Map a,out object result)
        {
            result=null;var utf=new UTF8Encoding(false);
            using(var pipe=new NamedPipeClientStream(".",Name(file),PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)){
                try{pipe.Connect(200);}catch(TimeoutException){
                    EventWaitHandle active;
                    if(EventWaitHandle.TryOpenExisting(@"Local\"+Name(file),out active)){
                        active.Dispose();throw new IOException("编辑器正在处理其他命令，请稍后重试。");
                    }return false;
                }
                using(var w=new StreamWriter(pipe,utf,4096,true){AutoFlush=true})
                using(var r=new StreamReader(pipe,utf,false,4096,true)){
                    w.WriteLine(Json.Codec.Serialize(new {name=n,arguments=a}));
                    string line=r.ReadLine();if(line==null)throw new IOException("编辑器连接已关闭。");
                    var answer=Json.Codec.DeserializeObject(line) as Map;
                    if(answer.Get("error")!=null)throw new InvalidDataException(answer.Str("error"));
                    result=answer.Get("value");return true;
                }
            }
        }
    }
}
