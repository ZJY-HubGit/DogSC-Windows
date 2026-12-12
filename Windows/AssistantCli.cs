using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace DogSC
{
    internal static class AssistantCli
    {
        const int ProbeMs=6500;
        static readonly Encoding Utf8=new UTF8Encoding(false);
        sealed class Candidate {public string Exe,Script,Version,Help; public string Label {get{return Script??Exe;}}}
        sealed class Reply {public int Code;public string Out,Error;}
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(SafeFileHandle job,uint code);

        static IEnumerable<string> Paths() {
            var dirs=new List<string>();
            foreach(var target in new[]{EnvironmentVariableTarget.Process,EnvironmentVariableTarget.User,EnvironmentVariableTarget.Machine}){
                string path="";
                try{path=Environment.GetEnvironmentVariable("PATH",target)??"";}catch(SecurityException){}
                foreach(string entry in path.Split(';')){
                    string dir=Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
                    if(dir.Length>=3 && Path.IsPathRooted(dir))dirs.Add(dir);
                }
            }
            return dirs.Distinct(StringComparer.OrdinalIgnoreCase);
        }
        static IEnumerable<string> Desktop(){
            var result=new List<string>();
            // Explorer-launched processes do not inherit the PATH injected by the Codex desktop shell.
            const string reg=@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            try{using(var packages=Registry.CurrentUser.OpenSubKey(reg)){
                if(packages!=null)foreach(var name in packages.GetSubKeyNames().Where(n=>Regex.IsMatch(n,@"^OpenAI\.Codex_[0-9.]+_(x64|arm64)__2p2nqsd0c76g0$",RegexOptions.IgnoreCase))
                    .OrderByDescending(n=>new Version(n.Split('_')[1]))){
                    using(var app=packages.OpenSubKey(name)){
                        string root=app==null?null:app.GetValue("PackageRootFolder") as string;
                        if(!String.IsNullOrEmpty(root))result.Add(Path.Combine(root,"app","resources","codex.exe"));
                    }
                }
            }}catch(SecurityException){}catch(UnauthorizedAccessException){}catch(IOException){}
            return result;
        }
        static IEnumerable<Candidate> Candidates(){
            string selected=Environment.GetEnvironmentVariable("DOGSC_CODEX_PATH");
            if(!String.IsNullOrWhiteSpace(selected)){
                selected=Environment.ExpandEnvironmentVariables(selected.Trim().Trim('"'));
                if(!Path.IsPathRooted(selected) || !selected.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !File.Exists(selected))
                    throw new FileNotFoundException("DOGSC_CODEX_PATH 应指向本机 Codex CLI 的完整 EXE 路径。");
                yield return new Candidate{Exe=selected};yield break;
            }
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var dirs=Paths().ToList();
            var native=dirs.Select(d=>Path.Combine(d,"codex.exe")).Concat(Desktop()).Concat(new[]{Path.Combine(local,"Microsoft","WinGet","Links","codex.exe")});
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string file in native)if(seen.Add(file) && File.Exists(file))yield return new Candidate{Exe=file};
            // npm's .cmd and .ps1 launchers require a command shell. Use the native binary, or node + the installed JS entry point.
            var roots=dirs.Concat(new[]{Path.Combine(roaming,"npm")}).Distinct(StringComparer.OrdinalIgnoreCase);
            var nodeDirs=dirs.Concat(new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs")}).ToList();
            foreach(string dir in roots) {
                var pkg=Path.Combine(dir,"node_modules","@openai","codex");
                string arch=String.Equals(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"),"ARM64",StringComparison.OrdinalIgnoreCase)?"arm64":"x64";
                string triple=arch=="arm64"?"aarch64-pc-windows-msvc":"x86_64-pc-windows-msvc";
                foreach(string root in new[]{Path.Combine(pkg,"node_modules","@openai","codex-win32-"+arch),Path.Combine(dir,"node_modules","@openai","codex-win32-"+arch),pkg}){
                    string file=Path.Combine(root,"vendor",triple,"codex","codex.exe");
                    if(seen.Add(file) && File.Exists(file))yield return new Candidate{Exe=file};
                }
                string script=Path.Combine(pkg,"bin","codex.js");
                if(!seen.Add(script)||!File.Exists(script))continue;
                string node=new[]{dir}.Concat(nodeDirs).Select(d=>Path.Combine(d,"node.exe")).FirstOrDefault(File.Exists);
                if(node!=null)yield return new Candidate{Exe=node,Script=script};
            }
        }
        static async Task<string> Drain(StreamReader reader){
            char[] buf=new char[2048];var output=new StringBuilder();int n;
            while((n=await reader.ReadAsync(buf,0,buf.Length).ConfigureAwait(false))>0){
                output.Append(buf,0,n);if(output.Length>32768)output.Remove(0,output.Length-32768);
            }return output.ToString();
        }
        static async Task Input(Stream stream,string prompt){
            using(stream){if(prompt!=null){byte[] bytes=Utf8.GetBytes(prompt);await stream.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false);}}
        }
        static Reply Execute(Candidate cli,IEnumerable<string> args,string folder,string input,int timeout,CancellationToken ct){
            ct.ThrowIfCancellationRequested();
            var argv=cli.Script==null?args:new[]{cli.Script}.Concat(args);
            var pi=new ProcessStartInfo(cli.Exe,String.Join(" ",argv.Select(CaptureTools.Quote))){
                WorkingDirectory=folder,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,UseShellExecute=false,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Utf8,StandardErrorEncoding=Utf8};
            using(var proc=Process.Start(pi))using(var job=CreateJobObject(IntPtr.Zero,null)){
                bool grouped=!job.IsInvalid && AssignProcessToJobObject(job,proc.Handle);
                var timer=Stopwatch.StartNew();var stdout=Drain(proc.StandardOutput);var stderr=Drain(proc.StandardError);var writer=Input(proc.StandardInput.BaseStream,input);
                try {
                    while(!proc.WaitForExit(60)){
                        ct.ThrowIfCancellationRequested();
                        if(timer.ElapsedMilliseconds>=timeout)throw new TimeoutException("Codex CLI 等待超时，请检查网络或切换模型后重试。");
                    }
                    ct.ThrowIfCancellationRequested();
                    // A failed executable can close stdin before reading the complete request.
                    var reads=Task.WhenAll(stdout,stderr);
                    if(!reads.Wait(2000,ct))throw new IOException("Codex CLI 的子进程未结束输出。");
                    if(proc.ExitCode==0 && !writer.Wait(2000,ct))throw new IOException("Codex CLI 未读完请求。");
                    else if(writer.IsFaulted)GC.KeepAlive(writer.Exception);
                    return new Reply{Code=proc.ExitCode,Out=stdout.Result,Error=stderr.Result};
                }finally{
                    if(grouped)TerminateJobObject(job,1);
                    try{if(!proc.HasExited){proc.Kill();proc.WaitForExit(900);}}catch(InvalidOperationException){}catch(Win32Exception){}
                }
            }
        }
        static Candidate Find(CancellationToken ct){
            string directory=Path.GetTempPath();bool present=false;
            foreach(var candidate in Candidates()){
                present=true;ct.ThrowIfCancellationRequested();
                try{
                    var version=Execute(candidate,new[]{"--version"},directory,null,ProbeMs,ct);
                    var match=Regex.Match(version.Out+"\n"+version.Error,@"(?im)^\s*(codex-cli\s+[\w.\-+]+)\s*$");
                    if(version.Code!=0 || !match.Success)continue;
                    var help=Execute(candidate,new[]{"exec","--help"},directory,null,ProbeMs,ct);
                    var options=help.Out+"\n"+help.Error;
                    if(help.Code!=0 || !options.Contains("--skip-git-repo-check") || !options.Contains("--output-last-message") || !options.Contains("--sandbox"))continue;
                    candidate.Version=match.Groups[1].Value;candidate.Help=options;return candidate;
                }catch(Win32Exception){}catch(IOException){}catch(UnauthorizedAccessException){}catch(TimeoutException){}
            }
            throw new FileNotFoundException(present?"已找到 Codex 程序，但它未能运行所需的 exec 命令。请更新 Codex CLI，或用 DOGSC_CODEX_PATH 指定可用的 codex.exe。":
                "未找到 Codex CLI。请安装 Codex 桌面应用或 CLI，也可用 DOGSC_CODEX_PATH 指定 codex.exe 的完整路径。");
        }
        static string LoginStatus(Candidate cli,CancellationToken ct){
            try{
                var reply=Execute(cli,new[]{"login","status"},Path.GetTempPath(),null,ProbeMs,ct);
                // The CLI can print a key hint, email address or provider identifier on this line.
                // Report only the recognized category, never the status output itself.
                string lines=Regex.Replace(reply.Out+"\n"+reply.Error,@"\x1b\[[0-9;]*[a-zA-Z]","");
                if(Regex.IsMatch(lines,@"(?im)^[ \t]*(?:you are |you're )?(?:not logged in|logged out|not authenticated)\b"))
                    return "尚未登录，点击“登录 Codex”。";
                if(reply.Code==0 && Regex.IsMatch(lines,@"(?im)^[ \t]*(?:you are |you're )?logged in\b"))return "已登录。";
            }catch(Win32Exception){}catch(IOException){}catch(UnauthorizedAccessException){}catch(TimeoutException){}
            return "该 CLI 无法确认登录状态。";
        }
        internal static string Check(CancellationToken ct){
            var cli=Find(ct);
            string cmd="& '"+cli.Exe.Replace("'","''")+"'";
            if(cli.Script!=null)cmd+=" '"+cli.Script.Replace("'","''")+"'";
            return cli.Version+"\r\n"+cli.Label+"\r\n"+LoginStatus(cli,ct)+"\r\nPowerShell 命令：\r\n"+cmd+" login status\r\n需要登录时运行：\r\n"+cmd+" login";
        }
        internal static void Login(){
            var cli=Find(CancellationToken.None);
            var args=cli.Script==null?"login":CaptureTools.Quote(cli.Script)+" login";
            var start=new ProcessStartInfo(cli.Exe,args){UseShellExecute=true,WindowStyle=ProcessWindowStyle.Normal,
                WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)};
            // The CLI owns its browser/terminal login; DogSC does not handle its credentials.
            using(Process.Start(start)){}
        }
        static string Failure(string errors,int code){
            if(Regex.IsMatch(errors,@"(?i)unauthori[sz]ed|401\b|not logged in|authentication|login required"))return "Codex CLI 需要登录。请在终端运行 codex login，完成后重试。";
            if(Regex.IsMatch(errors,@"(?i)quota|rate.limit|429\b"))return "Codex 服务的额度或速率限制已达到，请检查账户额度并稍后重试。";
            if(Regex.IsMatch(errors,@"(?i)model.{0,80}(unknown|invalid|not found|not supported|not available)|unsupported.model"))return "此账户无法使用指定的 Codex 模型。请清空模型字段以使用 CLI 默认模型。";
            if(Regex.IsMatch(errors,@"(?i)error sending request|network|connection.{0,12}(refused|reset)|timed out|dns"))return "Codex CLI 无法连接服务，请检查网络或代理后重试。";
            return "Codex CLI 退出，错误代码 "+code+"。可在终端运行 codex login status 检查本机登录。";
        }
        internal static string Run(string model,string prompt,CancellationToken ct){return RunTimed(model,prompt,ct,300000);}
        internal static string RunTimed(string model,string prompt,CancellationToken ct,int timeout){
            var cli=Find(ct);string temp=Path.Combine(Path.GetTempPath(),"DogSC-Codex-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try{
                string file=Path.Combine(temp,"reply.txt");
                var args=new List<string>{"exec","--skip-git-repo-check","--sandbox","read-only"};
                if(cli.Help.Contains("--ephemeral"))args.Add("--ephemeral");
                if(!String.IsNullOrWhiteSpace(model)){args.Add("--model");args.Add(model.Trim());}
                args.Add("--output-last-message");args.Add(file);args.Add("-");
                var result=Execute(cli,args,temp,prompt,timeout,ct);
                if(result.Code!=0)throw new InvalidOperationException(Failure(result.Error,result.Code));
                var output=new FileInfo(file);if(!output.Exists || output.Length==0)throw new InvalidDataException("Codex CLI 已结束，但没有写出最后一条回复。");
                if(output.Length>4*1024*1024)throw new InvalidDataException("Codex 回复超过 4 MB。");
                string answer=File.ReadAllText(file,Utf8);if(String.IsNullOrWhiteSpace(answer))throw new InvalidDataException("Codex CLI 返回了空白回复。");
                return answer;
            }finally{try{Directory.Delete(temp,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
    }
}
