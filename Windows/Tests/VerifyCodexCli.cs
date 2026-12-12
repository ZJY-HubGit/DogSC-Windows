using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class VerifyCodexCli
{
    static void Expect(bool condition,string msg){if(!condition)throw new InvalidDataException(msg);}
    static int Fake(string[] args){
        Console.OutputEncoding=new UTF8Encoding(false);
        if(args.SequenceEqual(new[]{"--version"})){Console.WriteLine("codex-cli 15.14.1-test");return 0;}
        if(args.SequenceEqual(new[]{"exec","--help"})){
            Console.WriteLine("--skip-git-repo-check --sandbox --ephemeral --output-last-message --model");return 0;
        }
        if(args.SequenceEqual(new[]{"login","status"})){
            string auth=Environment.GetEnvironmentVariable("DOGSC_TEST_CLI_AUTH");
            if(auth=="out"){Console.Error.WriteLine("Not logged in; PRIVATE-IDENTITY");return 1;}
            if(auth=="unknown"){Console.Error.WriteLine("External provider PROFILE=PRIVATE-IDENTITY");return 0;}
            if(auth=="false-success"){Console.Out.WriteLine("Logged in using PRIVATE-IDENTITY");return 3;}
            Console.Error.WriteLine("\x1b[32mLogged in using an API key: PRIVATE-IDENTITY\x1b[0m");return 0;
        }
        string qa=Environment.GetEnvironmentVariable("DOGSC_TEST_CLI_OUTPUT");
        if(args.SequenceEqual(new[]{"--waiting-child"})){File.WriteAllText(Path.Combine(qa,"child.pid"),Process.GetCurrentProcess().Id.ToString());Thread.Sleep(20000);return 0;}
        if(args.SequenceEqual(new[]{"login"})){File.WriteAllText(Path.Combine(qa,"login"),"fake login");return 0;}
        if(args.Length<7 || args[0]!="exec" || args.Last()!="-" || !args.Contains("--ephemeral") || !args.Contains("--skip-git-repo-check") || args[Array.IndexOf(args,"--sandbox")+1]!="read-only"){Console.Error.WriteLine("args");return 15;}
        string stage=Environment.GetEnvironmentVariable("DOGSC_TEST_CLI_STATE")??"ok";
        if(stage=="auth"){Console.Error.WriteLine("401 Unauthorized -- sample PRIVATE-diagnostic");return 2;}
        if(stage=="hang"){
            var pi=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--waiting-child"){UseShellExecute=false,CreateNoWindow=true};
            using(Process.Start(pi)){}Thread.Sleep(20000);return 0;
        }
        if(stage=="empty")return 0;
        byte[] message;
        using(var buffer=new MemoryStream()){Console.OpenStandardInput().CopyTo(buffer);message=buffer.ToArray();}
        if(message.Length<4 || (message[0]==239 && message[1]==187 && message[2]==191))return 16;
        byte[] noise=new byte[600000];
        for(int i=0;i<noise.Length;i++)noise[i]=65;
        Console.OpenStandardOutput().Write(noise,0,noise.Length);Console.OpenStandardError().Write(noise,0,noise.Length);
        string model=args.Contains("--model")?args[Array.IndexOf(args,"--model")+1]:"CLI default";
        File.WriteAllText(args[Array.IndexOf(args,"--output-last-message")+1],model+"\n"+new UTF8Encoding(false,true).GetString(message),new UTF8Encoding(false));
        return 0;
    }
    static object Call(Type t,string m,params object[] args){
        try{return t.GetMethod(m,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);}
        catch(TargetInvocationException e){throw e.InnerException;}
    }
    static void Reject<E>(Action a) where E:Exception{
        try{a();}catch(E){return;}throw new Exception("Expected "+typeof(E).Name);
    }
    static bool Alive(int pid){try{using(var p=Process.GetProcessById(pid))return !p.HasExited;}catch(ArgumentException){return false;}}
    static int Verify(string[] args){
        var cli=Assembly.LoadFrom(args[0]).GetType("DogSC.AssistantCli",true);
        string temp=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        string stub=Path.Combine(temp,"codex.exe");File.Copy(Assembly.GetExecutingAssembly().Location,stub,true);
        Environment.SetEnvironmentVariable("DOGSC_TEST_CLI_OUTPUT",temp);
        Environment.SetEnvironmentVariable("DOGSC_CODEX_PATH",stub);
        string result=(string)Call(cli,"Check",CancellationToken.None);
        Expect(result.Contains("15.14.1-test") && result.Contains(stub) && result.Contains("login status") && result.Contains("已登录") && !result.Contains("PRIVATE"),"CLI connection instructions or secret-safe status");
        foreach(var state in new[]{"out","unknown","false-success"}){
            Environment.SetEnvironmentVariable("DOGSC_TEST_CLI_AUTH",state);
            var message=(string)Call(cli,"Check",CancellationToken.None);
            Expect(message.Contains(state=="out"?"尚未登录":"无法确认登录状态") && !message.Contains("PRIVATE"),"Account status classification: "+state);
        }
        // Unknown custom-provider status must not prevent an actual request.
        string prompt="剪掉停顿 🎙\r\n输出 JSON，保留符号 & % $ \" 等。";
        string quotedModel="fake model \"测试\"";
        var answer=(string)Call(cli,"Run",quotedModel,prompt,CancellationToken.None);
        Expect(answer==quotedModel+"\n"+prompt,"UTF-8 prompt, exact quoted model, stderr/stdout drainage or output file failed");
        Expect((string)Call(cli,"Run","",prompt,CancellationToken.None)=="CLI default\n"+prompt,"Default model handling failed");
        Environment.SetEnvironmentVariable("DOGSC_TEST_CLI_STATE","empty");Reject<InvalidDataException>(()=>Call(cli,"Run","",prompt,CancellationToken.None));
        Environment.SetEnvironmentVariable("DOGSC_TEST_CLI_STATE","auth");
        try{Call(cli,"Run","",prompt,CancellationToken.None);throw new Exception("Expected failed login");}catch(InvalidOperationException ex){
            Expect(ex.Message.Contains("登录")&&!ex.Message.Contains("PRIVATE"),"Error or credential-safe diagnostics failed");}
        Environment.SetEnvironmentVariable("DOGSC_TEST_CLI_STATE","hang");
        Reject<TimeoutException>(()=>Call(cli,"RunTimed","",new string('P',3000000),CancellationToken.None,1200));
        string pid=Path.Combine(temp,"child.pid");Expect(File.Exists(pid) && !Alive(Int32.Parse(File.ReadAllText(pid))),"Timeout left the fake CLI's child alive");File.Delete(pid);
        using(var cts=new CancellationTokenSource()){
            var cancel=Task.Run(delegate{var timer=Stopwatch.StartNew();while(!File.Exists(pid) && timer.ElapsedMilliseconds<6000)Thread.Sleep(30);cts.Cancel();});
            Reject<OperationCanceledException>(()=>Call(cli,"Run","",new string('P',3000000),cts.Token));cancel.Wait();
        }
        Expect(File.Exists(pid) && !Alive(Int32.Parse(File.ReadAllText(pid))),"Cancellation left the fake CLI's child alive");
        Console.WriteLine("PASS mock Codex CLI discovery, UTF-8/chinese/emoji stdin, quoted model, default model, bounded stream drainage, errors, timeout and process-tree cancellation.");
        if(args.Contains("--simulate-login")){
            Call(cli,"Login");var timer=Stopwatch.StartNew();while(!File.Exists(Path.Combine(temp,"login"))&&timer.ElapsedMilliseconds<5000)Thread.Sleep(30);
            Expect(File.Exists(Path.Combine(temp,"login")),"Fake interactive login dispatch failed");Console.WriteLine("PASS mock interactive login argument.");
        }
        if(args.Contains("--installed")){
            Environment.SetEnvironmentVariable("DOGSC_CODEX_PATH",null);
            Environment.SetEnvironmentVariable("PATH",Environment.SystemDirectory);
            string actual=(string)Call(cli,"Check",CancellationToken.None);
            Expect(!actual.Contains("15.14.1-test"),"Real discovery chose the stub");
            string category=actual.Contains("尚未登录")?"signed out":actual.Contains("无法确认登录状态")?"undetermined":actual.Contains("已登录")?"signed in":"missing";
            Expect(category!="missing","Missing real CLI status classification");
            Console.WriteLine("PASS real nonbillable version/help/login status with stripped process PATH: "+actual.Split('\r','\n')[0]+", "+category);
        }
        return 0;
    }
    static int Main(string[] args){
        try{return Path.GetFileName(Assembly.GetExecutingAssembly().Location).Equals("codex.exe",StringComparison.OrdinalIgnoreCase)?Fake(args):Verify(args);}
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
