using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal static class PortPreferences
    {
        static readonly string directory=AppDomain.CurrentDomain.GetData("DogSC.PreferencesDirectory") as string ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DogSC.Windows.Port");
        static readonly string config=Path.Combine(directory,"preferences.json"),history=Path.Combine(directory,"recent.txt");
        public static string RecordingFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"DogSC"),ExportFolder=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        public static int FrameRate=60,DefaultHeight;
        public static bool SystemAudio=true,Pointer=true,CaptureTrace=true,Snapping=false,ExportSound=true,Dark=false,English=false;
        public static string ApiUrl=Environment.GetEnvironmentVariable("OPENAI_BASE_URL")??"https://api.openai.com/v1",ApiModel=Environment.GetEnvironmentVariable("OPENAI_MODEL")??"";
        public static int Provider;
        internal static string CliModel="",KeyEndpoint="",ProtectedKey="";
        internal static string SidebarPage="assets";
        internal static bool SidebarOpen=true;
        internal static double SidebarWidth=280;
        static PortPreferences(){
            try{if(File.Exists(config)){var m=Json.Codec.DeserializeObject(File.ReadAllText(config)) as Map;
                RecordingFolder=m.Str("recordingFolder",RecordingFolder);ExportFolder=m.Str("exportFolder",ExportFolder);FrameRate=m.Num("fps",60)==30?30:60;
                DefaultHeight=(int)m.Num("defaultHeight");Snapping=m.Flag("snap");Dark=m.Flag("dark");English=m.Flag("english");
                if(m.ContainsKey("systemAudio"))SystemAudio=m.Flag("systemAudio");if(m.ContainsKey("exportSound"))ExportSound=m.Flag("exportSound");
                if(m.ContainsKey("pointer"))Pointer=m.Flag("pointer");if(m.ContainsKey("trace"))CaptureTrace=m.Flag("trace");
                ApiUrl=m.Str("apiUrl",ApiUrl);ApiModel=m.Str("apiModel",ApiModel);Provider=(int)m.Num("provider")==1?1:0;
                CliModel=m.Str("cliModel");KeyEndpoint=m.Str("keyEndpoint");ProtectedKey=m.Str("protectedKey");
                string page=m.Str("sidebarPage");if(page=="ai"||page=="captions")SidebarPage=page;
                if(m.ContainsKey("sidebarOpen"))SidebarOpen=m.Flag("sidebarOpen");
                SidebarWidth=Math.Max(240,Math.Min(480,m.Num("sidebarWidth",280)));
            }}catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
        }
        public static void Save(){
            Directory.CreateDirectory(directory);var tmp=Path.Combine(directory,Guid.NewGuid().ToString("N")+".tmp");
            File.WriteAllText(tmp,Json.Codec.Serialize(new{recordingFolder=RecordingFolder,exportFolder=ExportFolder,fps=FrameRate,defaultHeight=DefaultHeight,
                snap=Snapping,systemAudio=SystemAudio,pointer=Pointer,trace=CaptureTrace,dark=Dark,english=English,exportSound=ExportSound,apiUrl=ApiUrl,apiModel=ApiModel,provider=Provider,
                cliModel=CliModel,keyEndpoint=KeyEndpoint,protectedKey=ProtectedKey,sidebarPage=SidebarPage,sidebarOpen=SidebarOpen,sidebarWidth=SidebarWidth}));
            try{
                for(int attempt=0;;attempt++){
                    try{if(File.Exists(config))File.Replace(tmp,config,null);else File.Move(tmp,config);break;}
                    catch(IOException error){
                        // Windows readers can temporarily deny the delete sharing needed by Replace.
                        int code=error.HResult & 0xffff;
                        if(attempt>=5 || (code!=32 && code!=33 && code!=80 && code!=183 && code!=1175))throw;
                        System.Threading.Thread.Sleep(25*(attempt+1));
                    }
                }
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        public static IEnumerable<string> RecentFiles(){try{return File.Exists(history)?File.ReadAllLines(history).Where(p=>File.Exists(p)||Directory.Exists(p)).Take(12).ToArray():new string[0];}catch(IOException){return new string[0];}}
        public static void Remember(string path){try{Directory.CreateDirectory(directory);File.WriteAllLines(history,new[]{path}.Concat(RecentFiles()).Distinct(StringComparer.OrdinalIgnoreCase).Take(12));}catch(IOException){}catch(UnauthorizedAccessException){}}
        public static void ShowSettings(IWin32Window owner){var f=new MacSettings();MacSheet.Own(f,owner);f.ShowDialog();}
    }
    internal static class PortLocale
    {
        static readonly Dictionary<string,string> english=new Dictionary<string,string>();
        static PortLocale(){
            using(var raw=Assembly.GetExecutingAssembly().GetManifestResourceStream("English")){
                if(raw!=null)using(var r=new StreamReader(raw)){string s;var re=new Regex("^\u0022(?<key>[^\u0022]+)\u0022\\s*=\\s*\u0022(?<value>[^\u0022]+)\u0022;");
                    while((s=r.ReadLine())!=null){var m=re.Match(s);if(m.Success)english[m.Groups["key"].Value]=m.Groups["value"].Value;}}
            }
        }
        public static string T(string source){string s;return PortPreferences.English&&source!=null&&english.TryGetValue(source,out s)?s:source;}
    }
}
