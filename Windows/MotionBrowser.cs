using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace DogSC
{
    internal sealed class MotionBrowser : IDisposable
    {
        readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=Int32.MaxValue };
        readonly ClientWebSocket socket=new ClientWebSocket();
        Process browser;
        SafeFileHandle browserJob;
        int sequence;
        static string Num(double v) {return v.ToString("0.########",CultureInfo.InvariantCulture);}
        static string Q(string file) {return "\""+file+"\"";}
        static string FindBrowser()
        {
            foreach (string folder in new[] {Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)})
                foreach(string sub in new[]{@"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe"})
                { string path=Path.Combine(folder,sub); if(File.Exists(path)) return path; }
            throw new FileNotFoundException("动效渲染需要安装 Microsoft Edge 或 Google Chrome。");
        }
        static Dictionary<string,object> Map(object obj) {return (Dictionary<string,object>)obj;}
        static string ReadEndpoint(int port)
        {
            using(var client=new WebClient { Proxy=null }) return client.DownloadString("http://127.0.0.1:"+port+"/json/list");
        }
        [StructLayout(LayoutKind.Sequential)] struct JobLimits
        {
            public long ProcessTime,JobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet,MaxWorkingSet;
            public uint ActiveProcesses;
            public UIntPtr Affinity;
            public uint Priority,Scheduling;
        }
        [StructLayout(LayoutKind.Sequential)] struct ExtendedJobLimits
        {
            public JobLimits Basic;
            public ulong Reads,Writes,Other,ReadBytes,WrittenBytes,OtherBytes;
            public UIntPtr ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref ExtendedJobLimits limits,uint size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
        static SafeFileHandle TrackProcessTree(Process process)
        {
            var job=CreateJobObject(IntPtr.Zero,null);
            var limits=new ExtendedJobLimits{Basic=new JobLimits{Flags=0x2000}}; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if(!job.IsInvalid && SetInformationJobObject(job,9,ref limits,(uint)Marshal.SizeOf(typeof(ExtendedJobLimits))) &&
                AssignProcessToJobObject(job,process.Handle))return job;
            job.Dispose();return null;
        }
        void Start(string profile)
        {
            var options=new ProcessStartInfo(FindBrowser(),"--headless=new --disable-extensions --disable-background-networking --no-first-run --no-default-browser-check --disable-sync --disable-component-update --disable-breakpad --disable-crash-reporter --hide-scrollbars --autoplay-policy=user-gesture-required --remote-debugging-address=127.0.0.1 --remote-debugging-port=0 --user-data-dir="+Q(profile)+" about:blank")
            {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
            browser=Process.Start(options);
            browserJob=TrackProcessTree(browser);
            string active=Path.Combine(profile,"DevToolsActivePort");
            var timer=Stopwatch.StartNew();
            while(timer.Elapsed.TotalSeconds<16)
            {
                if(browser.HasExited) throw new InvalidOperationException("浏览器渲染进程退出，代码 "+browser.ExitCode+"。");
                try
                {
                    if(File.Exists(active))
                    {
                        int port=int.Parse(File.ReadAllLines(active)[0], CultureInfo.InvariantCulture);
                        var pages=json.Deserialize<List<Dictionary<string,object>>>(ReadEndpoint(port));
                        foreach(var page in pages) if((string)page["type"]=="page")
                        {
                            using (var timeout=new CancellationTokenSource(12000))
                                socket.ConnectAsync(new Uri((string)page["webSocketDebuggerUrl"]),timeout.Token).GetAwaiter().GetResult();
                            return;
                        }
                    }
                }
                catch(IOException) {} catch(WebException) {}
                Thread.Sleep(80);
            }
            throw new TimeoutException("浏览器未能启动动效渲染。");
        }
        Dictionary<string,object> Call(string method,object parameters)
        {
            int id=++sequence;
            var data=Encoding.UTF8.GetBytes(json.Serialize(new {id=id,method=method,@params=parameters}));
            using(var timeout=new CancellationTokenSource(30000))
            {
                socket.SendAsync(new ArraySegment<byte>(data),WebSocketMessageType.Text,true,timeout.Token).GetAwaiter().GetResult();
                byte[] chunk=new byte[65536];
                while(true) using(var ms=new MemoryStream())
                {
                    WebSocketReceiveResult part;
                    do
                    {
                        part=socket.ReceiveAsync(new ArraySegment<byte>(chunk),timeout.Token).GetAwaiter().GetResult();
                        if(part.MessageType==WebSocketMessageType.Close) throw new IOException("动效页面已关闭。");
                        ms.Write(chunk,0,part.Count);
                    } while(!part.EndOfMessage);
                    var reply=json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(ms.ToArray()));
                    if(!reply.ContainsKey("id") || Convert.ToInt32(reply["id"])!=id) continue;
                    if(reply.ContainsKey("error")) throw new InvalidOperationException("动效："+Map(reply["error"])["message"]);
                    return Map(reply["result"]);
                }
            }
        }
        object Eval(string script)
        {
            var r=Call("Runtime.evaluate",new {expression=script,awaitPromise=true,returnByValue=true});
            if(r.ContainsKey("exceptionDetails"))
            {
                var details=Map(r["exceptionDetails"]); string msg=Convert.ToString(details["text"]);
                if(details.ContainsKey("exception")) {var ex=Map(details["exception"]); if(ex.ContainsKey("description")) msg=Convert.ToString(ex["description"]);}
                throw new InvalidDataException("动效页："+msg);
            }
            var result=Map(r["result"]); return result.ContainsKey("value")?result["value"]:null;
        }
        void Page(string html,int w,int h,bool fixedCssViewport)
        {
            Call("Network.enable",new {});
            Call("Network.emulateNetworkConditions",new {offline=true,latency=0,downloadThroughput=0,uploadThroughput=0});
            double deviceScale=fixedCssViewport?Math.Min(w,h)/1080.0:1.0;
            Call("Emulation.setDeviceMetricsOverride",new { width=(int)Math.Round(w/deviceScale),height=(int)Math.Round(h/deviceScale),deviceScaleFactor=deviceScale,mobile=false });
            Call("Emulation.setDefaultBackgroundColorOverride",new {color=new {r=0,g=0,b=0,a=0}});
            var frames=Call("Page.getFrameTree",new {});
            string frameId=(string)Map(Map(frames["frameTree"])["frame"])["id"];
            string head="<meta charset='utf-8'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; script-src 'unsafe-inline' 'wasm-unsafe-eval' data:; style-src 'unsafe-inline' data:; img-src data: blob:; font-src data:; media-src data: blob:; form-action 'none'; base-uri 'none'\"><script>window.__dogscTimelineControlled=true;</script>";
            // Keep the document's doctype and standards mode when injecting timeline controls.
            var marker=Regex.Match(html,@"<head\b[^>]*>",RegexOptions.IgnoreCase);
            if(marker.Success) html=html.Insert(marker.Index+marker.Length,head);
            else html="<!doctype html>"+head+Regex.Replace(html,@"^\s*<!doctype[^>]+>","",RegexOptions.IgnoreCase);
            Call("Page.setDocumentContent",new {frameId=frameId,html=html});
        }
        byte[] Frame(double t)
        {
            Eval("(async()=>{const t="+Num(t)+"; if(typeof window.dogsc?.seek==='function') await window.dogsc.seek(t); else if(typeof window.renderAt==='function') await window.renderAt(t); for(const a of document.getAnimations()){a.pause();a.currentTime=t*1000;} await document.fonts.ready; return true;})()");
            var frame=Call("Page.captureScreenshot",new { format="png", fromSurface=true, optimizeForSpeed=true });
            return Convert.FromBase64String((string)frame["data"]);
        }
        void Html(string file,string changes,int w,int h)
        {
            Page(File.ReadAllText(file),w,h,true);
            string init=@"(async()=>{
const defaults=JSON.parse(document.getElementById('dogsc-params')?.textContent||'{}');
const p=Object.assign({},defaults,CHANGES);
let css=''; for(const [k,value] of Object.entries(p)){
 const v=String(value); document.documentElement.style.setProperty('--'+k,v);
 css+='--'+CSS.escape(k)+':'+v.replace(/[;{}<>]/g,'')+' !important;';
 for(const el of document.querySelectorAll('[data-param]')) if(el.dataset.param===k){el.textContent=v;el.removeAttribute('data-split-done');}
}
const s=document.createElement('style'); s.textContent='*, *::before, *::after, :root {'+css+'}.dogsc-unit{padding:.4em;margin:-.4em}';document.head.appendChild(s);
for(const el of document.querySelectorAll('[data-split]:not([data-split-done])')){
 const parts=el.dataset.split==='words'?el.textContent.split(/(\s+)/):[...el.textContent];el.textContent='';
 let i=0;const n=parts.filter(x=>x.trim()).length;
 for(const text of parts){if(!text.trim()){el.append(text);continue;}const span=document.createElement('span');span.textContent=text;span.className='dogsc-unit';span.style.setProperty('--i',i++);span.style.setProperty('--n',n);el.append(span);}
 el.setAttribute('data-split-done','');
}
if(window.dogsc?.params) await window.dogsc.params(p);
await Promise.all(Array.from(document.images).map(i=>i.decode().catch(()=>{})));await document.fonts.ready; return true;
})()";
            Eval(init.Replace("CHANGES",changes));
        }
        static string RuntimeFile(string name)
        {
            foreach (var folder in new[]{"motion-runtime","MotionRuntime",Path.Combine("Windows","MotionRuntime")})
            {
                string f=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,folder,name);
                if(File.Exists(f)) return f;
            }
            throw new FileNotFoundException("随附 Rive 运行库缺少 "+name);
        }
        void Rive(string file,string changes,int w,int h)
        {
            Page("<html><head></head><body style='margin:0'><canvas id='stage'></canvas></body></html>",w,h,false);
            string lib=File.ReadAllText(RuntimeFile("canvas_advanced.mjs")).Replace("export default Rive;","");
            string wasm=Convert.ToBase64String(File.ReadAllBytes(RuntimeFile("rive.wasm")));
            string content=Convert.ToBase64String(File.ReadAllBytes(file));
            Eval(lib+"\n(async()=>{const bytes=s=>Uint8Array.from(atob(s),c=>c.charCodeAt(0)); const r=await Rive({wasmBinary:bytes('"+wasm+"')});const file=await r.load(bytes('"+content+"'));const options="+changes+@";
const b=options.artboard?file.artboardByName(options.artboard):file.defaultArtboard();
if(!b) throw Error('画板不存在');
const canvas=document.getElementById('stage');canvas.width=innerWidth;canvas.height=innerHeight;
const renderer=r.makeRenderer(canvas);
const sm=(options.stateMachine?b.stateMachineByName(options.stateMachine):(!options.animation&&b.stateMachineCount()?b.stateMachineByIndex(0):null));
const a=options.animation?b.animationByName(options.animation):(!sm&&b.animationCount()?b.animationByIndex(0):null);
if(options.animation&&!a||options.stateMachine&&!sm) throw Error('动效名称不存在');
const player=sm?new r.StateMachineInstance(sm,b):a?new r.LinearAnimationInstance(a,b):null;
const vm=file.defaultArtboardViewModel(b);
if(vm){const inst=vm.defaultInstance()||vm.instance();if(inst){b.bindViewModelInstance(inst);if(sm)player.bindViewModelInstance(inst);
for(const [key,val] of Object.entries(options)){for(const type of ['number','boolean','string','enum','color']){try{const field=inst[type](key);if(!field)continue;if(type==='color'){const rgb=String(val).replace('#','');field.value=parseInt('ff'+rgb,16)>>>0;}else field.value=val;break;}catch{}}}}}
if(sm) for(let i=0;i<player.inputCount();i++){const v=player.input(i);if(!(v.name in options))continue;
const value=options[v.name];if(v.type===r.SMIInput.bool)v.asBool().value=!!value;else if(v.type===r.SMIInput.number)v.asNumber().value=Number(value);else if(value)v.asTrigger().fire();}
let last=0;window.dogsc={seek(t){const dt=Math.max(0,t-last);last=t;renderer.clear();
if(sm) player.advanceAndApply(dt);else{if(a){player.advance(dt);player.apply(1);}b.advance(dt);}
renderer.save();renderer.align(r.Fit.contain,r.Alignment.center,{minX:0,minY:0,maxX:canvas.width,maxY:canvas.height},b.bounds);b.draw(renderer);renderer.restore();r.resolveAnimationFrame();}};return true;
})()");
        }
        internal static string Defaults(string file)
        {
            if(Path.GetExtension(file).Equals(".riv",StringComparison.OrdinalIgnoreCase)) return "{}";
            var match=Regex.Match(File.ReadAllText(file),@"<script\b[^>]*\bid\s*=\s*['""]dogsc-params['""][^>]*>([\s\S]*?)</script\s*>",RegexOptions.IgnoreCase);
            return match.Success?match.Groups[1].Value.Trim():"{}";
        }
        internal static double Duration(string file)
        {
            if(Path.GetExtension(file).Equals(".riv",StringComparison.OrdinalIgnoreCase)) return 3;
            string page=File.ReadAllText(file);
            foreach(Match meta in Regex.Matches(page,@"<meta\s[^>]+>",RegexOptions.IgnoreCase))
            {
                if(!Regex.IsMatch(meta.Value,@"name\s*=\s*['""]dogsc-duration['""]",RegexOptions.IgnoreCase)) continue;
                var v=Regex.Match(meta.Value,@"content\s*=\s*['""]([0-9.]+)['""]",RegexOptions.IgnoreCase);
                double t;if(v.Success && Double.TryParse(v.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out t) && t>0) return t;
            }
            return 3;
        }
        internal static void Render(EffectLayer layer,string output,string working,string ffmpeg,int w,int h,double seconds,double fps,Action<string> progress)
        {
            using(var page=new MotionBrowser())
            {
                page.OpenLayer(layer,working,w,h);
                var pi=new ProcessStartInfo(ffmpeg,"-nostdin -y -loglevel error -f image2pipe -framerate "+Num(fps)+" -i pipe:0 -c:v qtrle -pix_fmt argb "+Q(output))
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true};
                using(var p=Process.Start(pi))
                {
                    var errors=new StringBuilder();p.ErrorDataReceived+=delegate(object o,DataReceivedEventArgs e){if(e.Data!=null) errors.AppendLine(e.Data);};
                    p.BeginErrorReadLine();
                    try
                    {
                        var stream=p.StandardInput.BaseStream;int frames=Math.Max(1,(int)Math.Ceiling(seconds*fps-0.000001));
                        for(int i=0;i<frames;i++)
                        {
                            if(progress!=null && i%4==0) progress("渲染动效 "+(i+1)+" / "+frames);
                            byte[] png=page.Frame(layer.SourceStart+i*layer.Rate/fps);stream.Write(png,0,png.Length);
                        }
                        stream.Close();p.WaitForExit();
                        if(p.ExitCode!=0) throw new InvalidDataException("动效编码："+errors);
                    }
                    finally {if(!p.HasExited){p.Kill();p.WaitForExit();}}
                }
            }
        }
        void OpenLayer(EffectLayer layer,string working,int w,int h)
        {
            var overrides=String.IsNullOrWhiteSpace(layer.Parameters)?new Dictionary<string,object>():json.Deserialize<Dictionary<string,object>>(layer.Parameters);
            string changes=json.Serialize(overrides);
            Start(Path.Combine(working,"profile"+Guid.NewGuid().ToString("N")));
            if(Path.GetExtension(layer.File).Equals(".riv",StringComparison.OrdinalIgnoreCase))Rive(layer.File,changes,w,h);else Html(layer.File,changes,w,h);
        }
        internal static void PreviewFrames(EffectLayer layer,string working,int w,int h,double sourceStart,int count,double fps,Action<int,byte[]> accept,System.Threading.CancellationToken token)
        {
            using(var page=new MotionBrowser()){
                token.ThrowIfCancellationRequested();page.OpenLayer(layer,working,w,h);
                for(int i=0;i<count;i++){token.ThrowIfCancellationRequested();accept(i,page.Frame(sourceStart+i*layer.Rate/fps));}
            }
        }
        public void Dispose()
        {
            try { if(socket.State==WebSocketState.Open)
            {
                var msg=Encoding.UTF8.GetBytes("{\"id\":999999,\"method\":\"Browser.close\"}");
                using(var ct=new CancellationTokenSource(1500)) socket.SendAsync(new ArraySegment<byte>(msg),WebSocketMessageType.Text,true,ct.Token).Wait(ct.Token);
            }} catch(Exception){} finally { socket.Dispose(); }
            if(browser!=null)
            {
                try {if(!browser.HasExited && !browser.WaitForExit(3000)){browser.Kill();browser.WaitForExit();}}
                finally {if(browserJob!=null)browserJob.Dispose();browser.Dispose();}
            }
        }
    }
}


