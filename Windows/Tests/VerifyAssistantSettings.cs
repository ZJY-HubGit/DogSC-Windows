using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Run with the path to a built DogSC.exe. Four separate child processes share only a
// disposable preferences directory and a deterministic loopback service; no user key is read.
internal static class VerifyAssistantSettings
{
    const string FixtureKey="DogSC-local-QA-fake-key",ApiModel="qa-api-model",CliModel="qa-cli-model";
    static readonly BindingFlags Members=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    static void Check(bool ok,string error){if(!ok)throw new InvalidOperationException(error);}
    static T Control<T>(object form,string field){return (T)form.GetType().GetField(field,Members).GetValue(form);}
    static void Click(Form f,string name){var b=Control<Button>(f,name);Check(b.Enabled,name+" button disabled");typeof(Button).GetMethod("OnClick",Members).Invoke(b,new object[]{EventArgs.Empty});}
    static void Wait(Form f){
        var clock=Stopwatch.StartNew();while(!Control<Button>(f,"check").Enabled&&clock.ElapsedMilliseconds<12000){Application.DoEvents();Thread.Sleep(10);}
        Check(Control<Button>(f,"check").Enabled,"Assistant request did not finish");
    }
    static Form Open(Assembly app,object project){return (Form)Activator.CreateInstance(app.GetType("DogSC.AssistantActions",true),Members,null,new object[]{project},null);}
    static Map Config(string prefs){return Json.Deserialize<Map>(File.ReadAllText(Path.Combine(prefs,"preferences.json")));}
    static void Saved(Form form){Click(form,"save");var feedback=Control<TextBox>(form,"review").Text;Check(feedback.Contains("已保存"),"Save connection failed: "+feedback);}
    static void SaveWhileReadLocked(Form form,Type prefType,string prefs)
    {
        using(var ready=new ManualResetEvent(false))using(var begin=new ManualResetEvent(false)){
            var holder=Task.Run(()=>{using(var reader=new FileStream(Path.Combine(prefs,"preferences.json"),FileMode.Open,FileAccess.Read,FileShare.Read)){
                ready.Set();begin.WaitOne(2000);Thread.Sleep(80);}});
            Check(ready.WaitOne(3000),"Reader did not acquire the temporary file");begin.Set();
            try{Saved(form);}
            catch(Exception e){
                try{prefType.GetMethod("Save",BindingFlags.Public|BindingFlags.Static).Invoke(null,null);}
                catch(TargetInvocationException cause){var failure=cause.GetBaseException();
                    throw new IOException(e.Message+"; same replacement HRESULT=0x"+failure.HResult.ToString("X8")+" (Win32 "+(failure.HResult&65535)+")");}
                throw;
            }finally{holder.Wait();}
        }
    }

    static void Step(string name,string exe,string prefs,string url)
    {
        AppDomain.CurrentDomain.SetData("DogSC.PreferencesDirectory",prefs);
        Environment.SetEnvironmentVariable("OPENAI_API_KEY",null);Environment.SetEnvironmentVariable("OPENAI_BASE_URL","http://127.0.0.1:1/unused");
        Environment.SetEnvironmentVariable("OPENAI_MODEL",null);
        var app=Assembly.LoadFrom(exe);var prefType=app.GetType("DogSC.PortPreferences",true);
        var directory=(string)prefType.GetField("directory",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        Check(Path.GetFullPath(directory)==Path.GetFullPath(prefs),"Preferences isolation failed");
        var type=app.GetType("DogSC.EditorProject",true);object project=null;
        if(name=="retry"){
            project=Activator.CreateInstance(type);var clip=Activator.CreateInstance(app.GetType("DogSC.EditorClip",true));
            clip.GetType().GetField("File").SetValue(clip,Path.Combine(prefs,"fixture.mp4"));clip.GetType().GetField("End").SetValue(clip,2.0);
            ((IList)type.GetField("Clips").GetValue(project)).Add(clip);
        }
        using(var f=Open(app,project)){
            var provider=Control<ComboBox>(f,"provider");var model=Control<TextBox>(f,"model");var endpoint=Control<TextBox>(f,"endpoint");
            var key=Control<TextBox>(f,"key");var remember=Control<CheckBox>(f,"remember");var review=Control<TextBox>(f,"review");
            if(name=="save"){
                Check(provider.SelectedIndex==0&&model.Text.Length==0,"Unexpected fresh CLI configuration");
                model.Text=CliModel;Saved(f);provider.SelectedIndex=1;Check(model.Text.Length==0,"CLI model reused by API");
                endpoint.Text=url;Check(key.Text.Length==0&&!remember.Checked,"Fresh endpoint had credentials");
                key.Text=FixtureKey;remember.Checked=true;Click(f,"check");Wait(f);
                var options=Control<ComboBox>(f,"choices");Check(options.Items.Contains(ApiModel)&&review.Text.Contains(ApiModel),"Model list was not populated");
                options.SelectedItem=ApiModel;Check(model.Text==ApiModel,"Choosing from model list did not populate model ID");Saved(f);
                provider.SelectedIndex=0;Check(model.Text==CliModel,"CLI model lost");provider.SelectedIndex=1;Check(model.Text==ApiModel,"API model lost");
                string text=File.ReadAllText(Path.Combine(prefs,"preferences.json"));
                Check(!text.Contains(FixtureKey)&&!text.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes(FixtureKey))),"Key written as plaintext or base64");
                Map state=Config(prefs);string scope=(string)state["keyEndpoint"];Check(scope==url+"/chat/completions","Key scope is not the canonical endpoint");
                byte[] clear=ProtectedData.Unprotect(Convert.FromBase64String((string)state["protectedKey"]),Encoding.UTF8.GetBytes(scope),DataProtectionScope.CurrentUser);
                try{Check(Encoding.UTF8.GetString(clear)==FixtureKey,"Unexpected DPAPI plaintext");}finally{Array.Clear(clear,0,clear.Length);}
                Check((string)state["cliModel"]==CliModel&&(string)state["apiModel"]==ApiModel,"Model IDs not separately persisted");
            }else if(name=="retry"){
                Check(provider.SelectedIndex==1&&key.Text==FixtureKey&&remember.Checked&&model.Text==ApiModel,"New process did not restore saved connection");
                provider.SelectedIndex=0;Check(model.Text==CliModel,"New process lost CLI model");provider.SelectedIndex=1;
                endpoint.Text=url+"/different";Check(key.Text.Length==0&&!remember.Checked,"Key incorrectly reused at different endpoint");
                Click(f,"check");Wait(f);Check(review.Text.Contains(ApiModel),"Alternate endpoint did not receive anonymous request");
                endpoint.Text=url+"/chat/completions/";Check(key.Text==FixtureKey&&remember.Checked,"Equivalent complete URL lost key");
                var request=Control<TextBox>(f,"request");request.Text="Split at one second";model.Text="qa-nonexistent";
                var apply=Control<Button>(f,"apply");string before=(string)type.GetMethod("Serialize").Invoke(project,null);
                Click(f,"generate");Wait(f);Check(!apply.Enabled&&review.Text.Contains("404")&&review.Text.Contains("unknown model"),"Provider error was not recoverable in the UI");
                model.Text=ApiModel;request.Text="TEST_BAD_ACTION";Click(f,"generate");Wait(f);
                Check(!apply.Enabled&&review.Text.Contains("第 1 项"),"Invalid action was not rejected");
                request.Text="TEST_GOOD_ACTION";Click(f,"generate");Wait(f);
                Check(apply.Enabled&&review.Text.Contains("timeline_split"),"Retry after bad plan did not produce a valid proposal");
                Check((string)type.GetMethod("Serialize").Invoke(project,null)==before,"Rejected/pending edits changed the project");
                Click(f,"apply");Check(((IList)type.GetField("Clips").GetValue(project)).Count==2,"Validated edit did not apply");
            }else if(name=="forget"||name=="locked-forget"){
                Check(remember.Checked&&key.Text==FixtureKey,"Initial remembered value missing");remember.Checked=false;
                if(name=="locked-forget")SaveWhileReadLocked(f,prefType,prefs);else Saved(f);
                var state=Config(prefs);Check((string)state["protectedKey"]==""&&(string)state["keyEndpoint"]=="","Stored credential remained after disabling remember");
            }else if(name=="fresh"){
                Check(!remember.Checked&&key.Text.Length==0&&model.Text==ApiModel,"Forgotten credentials returned on restart");
            }else throw new ArgumentException("Unknown test phase");
        }
        Console.WriteLine(name+" PASS");
    }

    static string Quote(string s){return "\""+s+"\"";}
    static void RunChild(string name,string exe,string prefs,string url){
        var start=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--worker "+name+" "+Quote(exe)+" "+Quote(prefs)+" "+Quote(url)){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        using(var p=Process.Start(start)){
            var output=p.StandardOutput.ReadToEndAsync();var errors=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(30000)){p.Kill();throw new TimeoutException(name+" worker timed out");}
            Check(p.ExitCode==0,name+" worker failed: "+errors.Result);Console.Write(output.Result);
        }
    }
    static void Serve(TcpListener listener){
        // One model listing from connection settings, one anonymous listing at another endpoint,
        // and three plan attempts from an editor in a new process.
        for(int i=0;i<5;i++)using(var peer=listener.AcceptTcpClient())using(var stream=peer.GetStream()){
            stream.ReadTimeout=12000;var header=new StringBuilder();
            while(header.Length<16384){int b=stream.ReadByte();Check(b>=0,"HTTP header EOF");header.Append((char)b);if(b==10&&header.ToString().EndsWith("\r\n\r\n"))break;}
            string headers=header.ToString();bool listing=i<2,alternate=i==1;
            Check(headers.StartsWith(listing?"GET "+(alternate?"/v1/different/models":"/v1/models")+" ":"POST /v1/chat/completions "),"Incorrect route");
            if(alternate)Check(!Regex.IsMatch(headers,"(?im)^Authorization:"),"Credential forwarded to another endpoint");
            else Check(headers.Contains("Bearer "+FixtureKey),"Original endpoint did not receive its synthetic credential");
            int status=200;string body;
            if(listing)body=Json.Serialize(new{data=new[]{new{id=ApiModel},new{id="qa-alternative"}}});
            else{
                int length=Int32.Parse(Regex.Match(headers,@"(?im)^Content-Length:\s*(\d+)").Groups[1].Value);Check(length<1024*1024,"Request too large");
                byte[] bytes=new byte[length];for(int at=0;at<length;){int read=stream.Read(bytes,at,length-at);Check(read>0,"HTTP body EOF");at+=read;}
                string payload=Encoding.UTF8.GetString(bytes);var data=Json.Deserialize<Map>(payload);
                if(i==2){Check((string)data["model"]=="qa-nonexistent","Wrong model fixture request missing");status=404;body=Json.Serialize(new{error=new{message="unknown model"}});}
                else{
                    bool invalid=i==3;Check((string)data["model"]==ApiModel&&payload.Contains(invalid?"TEST_BAD_ACTION":"TEST_GOOD_ACTION"),"Wrong request ordering/content");
                    string plan=Json.Serialize(new{summary="QA edit",actions=new[]{new{name=invalid?"unlisted_test_action":"timeline_split",arguments=new{time=1}}}});
                    body=Json.Serialize(new{choices=new[]{new{message=new{content=plan}}}});
                }
            }
            var dataBytes=Encoding.UTF8.GetBytes(body);var response=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+" QA\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: "+dataBytes.Length+"\r\nConnection: close\r\n\r\n");
            stream.Write(response,0,response.Length);stream.Write(dataBytes,0,dataBytes.Length);stream.Flush();
        }
    }
    [STAThread]static int Main(string[] args){
        try{
            if(args.Length==5&&args[0]=="--worker"){Step(args[1],args[2],args[3],args[4]);return 0;}
            bool locked=args.Length==2&&args[1]=="--locked-forget";
            if(args.Length!=1&&!locked)throw new ArgumentException("Usage: VerifyAssistantSettings.exe DogSC.exe [--locked-forget]");
            string exe=Path.GetFullPath(args[0]),prefs=Path.Combine(Path.GetTempPath(),"DogSC-AI-QA-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(prefs);
            var listener=new TcpListener(IPAddress.Loopback,0);
            try{
                var fixture=Path.Combine(prefs,"fixture.mp4");var si=new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(exe),"ffmpeg.exe"),
                    "-nostdin -v error -f lavfi -i color=s=160x96:r=10:d=2 -c:v libx264 -pix_fmt yuv420p "+Quote(fixture)){UseShellExecute=false,CreateNoWindow=true};
                using(var p=Process.Start(si)){if(!p.WaitForExit(10000)){p.Kill();throw new TimeoutException("Fixture encoder timed out");}Check(p.ExitCode==0,"Fixture encoding failed");}
                listener.Start();string url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/v1";var serving=Task.Run(()=>Serve(listener));
                foreach(var phase in new[]{"save","retry",locked?"locked-forget":"forget","fresh"})RunChild(phase,exe,prefs,url);
                Check(serving.Wait(3000),"Fixture server did not receive all five expected requests");
            }finally{listener.Stop();foreach(var leaf in new[]{"fixture.mp4","preferences.json"}){var path=Path.Combine(prefs,leaf);if(File.Exists(path))File.Delete(path);}
                if(Directory.GetFileSystemEntries(prefs).Length==0)Directory.Delete(prefs);}
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);return 1;}
    }
}
