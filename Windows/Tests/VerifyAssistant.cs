using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// Compile for x64 .NET Framework with System.Windows.Forms and System.Web.Extensions.
// Arguments are a built DogSC.exe and an existing disposable two-second media fixture.
internal static class VerifyAssistant
{
    static readonly BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    static void Check(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
    static T Field<T>(object o,string name){return (T)o.GetType().GetField(name,Fields).GetValue(o);}
    static void Set(object o,string name,object value){o.GetType().GetField(name,Fields).SetValue(o,value);}
    static void Write(Stream s,string text){byte[] b=Encoding.UTF8.GetBytes(text);s.Write(b,0,b.Length);s.Flush();}
    static void Reply(TcpListener listener)
    {
        using(var peer=listener.AcceptTcpClient())using(var stream=peer.GetStream()){
            stream.ReadTimeout=5000;stream.WriteTimeout=5000;
            var header=new StringBuilder();int b;
            while((b=stream.ReadByte())>=0 && header.Length<16384){header.Append((char)b);if(b==10&&header.ToString().EndsWith("\r\n\r\n"))break;}
            string headers=header.ToString();
            Check(headers.StartsWith("POST /v1/chat/completions "),"Unexpected route");
            Check(!Regex.IsMatch(headers,"(?im)^Authorization:"),"Fixture must not send credentials");
            if(headers.IndexOf("100-continue",StringComparison.OrdinalIgnoreCase)>=0)Write(stream,"HTTP/1.1 100 Continue\r\n\r\n");
            var size=Regex.Match(headers,@"(?im)^Content-Length:\s*(\d+)");
            Check(size.Success,"Missing request size");int length=Int32.Parse(size.Groups[1].Value);Check(length>0 && length<1024*1024,"Unexpected payload size");
            var bytes=new byte[length];int offset=0;
            while(offset<length){int count=stream.Read(bytes,offset,length-offset);if(count==0)throw new EndOfStreamException();offset+=count;}
            var payload=Json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(bytes));
            Check((string)payload["model"]=="test-loopback" && Json.Serialize(payload["messages"]).Contains("TEST_SPLIT_1S"),"Prompt not carried to fixture");
            string plan=Json.Serialize(new{summary="Test split",actions=new[]{new{name="timeline_split",arguments=new{time=1}}}});
            string answer=Json.Serialize(new{choices=new[]{new{message=new{role="assistant",content=plan}}}});
            Write(stream,"HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nConnection: close\r\nContent-Length: "+Encoding.UTF8.GetByteCount(answer)+"\r\n\r\n"+answer);
        }
    }
    static void CheckStyle(Assembly app,object source,bool modern)
    {
        Type model=source.GetType();var project=model.GetMethod("Deserialize").Invoke(null,new[]{model.GetMethod("Serialize").Invoke(source,null)});
        object fx=Field<object>(project,"Effects");var sty=fx.GetType().GetProperty("SubtitleStyle");
        sty.SetValue(fx,modern?Activator.CreateInstance(app.GetType("DogSC.CaptionAppearance",true)):null,null);
        var values=new Dictionary<string,object>{{"font","Arial"},{"size",34},{"fade",true},{"top",true}};
        var call=app.GetType("DogSC.ProjectMcp",true).GetMethod("Call",BindingFlags.NonPublic|BindingFlags.Static);
        call.Invoke(null,new object[]{project,"subtitles_style",values});
        project=model.GetMethod("Deserialize").Invoke(null,new[]{model.GetMethod("Serialize").Invoke(project,null)});fx=Field<object>(project,"Effects");
        Check((string)fx.GetType().GetProperty("SubtitleFont").GetValue(fx,null)=="Arial" &&
            (int)fx.GetType().GetProperty("SubtitleSize").GetValue(fx,null)==34 &&
            (bool)fx.GetType().GetProperty("SubtitleTop").GetValue(fx,null) &&
            (bool)fx.GetType().GetProperty("SubtitleFade").GetValue(fx,null),"Legacy subtitle fields did not round-trip");
        var current=sty.GetValue(fx,null);
        if(modern)Check(Field<string>(current,"FontFamily")=="Arial" && Math.Abs(Field<double>(current,"FontScale")-34/288.0)<1e-9 &&
            Field<string>(current,"Entrance")=="fade","Modern subtitle fields did not round-trip");
        else Check(current==null,"Legacy document was unexpectedly upgraded");
    }
    [STAThread] static int Main(string[] args)
    {
        if(args.Length!=2){Console.Error.WriteLine("Usage: VerifyAssistant.exe DogSC.exe sample.mp4");return 2;}
        string prefs=Path.Combine(Path.GetTempPath(),"dogsc-test-"+Guid.NewGuid().ToString("N"));
        try{
            AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",prefs);
            string media=Path.GetFullPath(args[1]);Check(File.Exists(media),"Fixture missing");var app=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            var model=app.GetType("DogSC.EditorProject",true);var project=Activator.CreateInstance(model);var clip=Activator.CreateInstance(app.GetType("DogSC.EditorClip",true));
            Set(clip,"File",media);Set(clip,"End",2.0);Field<IList>(project,"Clips").Add(clip);
            string initial=(string)model.GetMethod("Serialize").Invoke(project,null);
            // The process never contacts an external service or imports API credentials.
            Environment.SetEnvironmentVariable("OPENAI_API_KEY",null);WebRequest.DefaultWebProxy=null;
            var local=new TcpListener(IPAddress.Loopback,0);local.Start();
            try{
                var serving=Task.Run(()=>Reply(local));int port=((IPEndPoint)local.LocalEndpoint).Port;
                using(var form=(Form)Activator.CreateInstance(app.GetType("DogSC.AssistantActions",true),Fields,null,new[]{project},null)){
                    Field<ComboBox>(form,"provider").SelectedIndex=1;Field<TextBox>(form,"endpoint").Text="http://127.0.0.1:"+port+"/v1";
                    Field<TextBox>(form,"key").Clear();Field<TextBox>(form,"model").Text="test-loopback";Field<TextBox>(form,"request").Text="TEST_SPLIT_1S";
                    var generating=(Task)form.GetType().GetMethod("Generate",Fields).Invoke(form,null);
                    var sw=Stopwatch.StartNew();
                    while((!generating.IsCompleted || !serving.IsCompleted)&&sw.ElapsedMilliseconds<20000){Application.DoEvents();Thread.Sleep(10);}
                    Check(generating.IsCompleted && serving.IsCompleted,"Loopback exchange timed out");Task.WaitAll(generating,serving);
                    Check((string)model.GetMethod("Serialize").Invoke(project,null)==initial,"Generate mutated the project before Apply");
                    var apply=Field<Button>(form,"apply");Check(apply.Enabled && Field<TextBox>(form,"review").Text.Contains("timeline_split"),"Generated plan not offered for review");
                    typeof(Button).GetMethod("OnClick",Fields).Invoke(apply,new object[]{EventArgs.Empty});
                    Check(form.DialogResult==DialogResult.OK && Field<IList>(project,"Clips").Count==2,"Reviewed action did not split");
                    var clips=Field<IList>(project,"Clips");Check(Field<double>(clips[0],"End")==1 && Field<double>(clips[1],"Start")==1,"Unexpected split boundaries");
                }
            }finally{local.Stop();}
            CheckStyle(app,project,false);CheckStyle(app,project,true);
            Console.WriteLine("PASS loopback Chat Completions, unchanged before Apply, split at 1s, legacy and modern subtitle style round-trip");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex.GetBaseException());return 1;}
        finally{string f=Path.Combine(prefs,"preferences.json");if(File.Exists(f))File.Delete(f);if(Directory.Exists(prefs)&&Directory.GetFileSystemEntries(prefs).Length==0)Directory.Delete(prefs);}
    }
}
