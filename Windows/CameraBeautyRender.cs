using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Graph = DogSC.EffectsRender.Graph;

namespace DogSC
{
    internal static class CameraBeautyRender
    {
        static string N(double value){return value.ToString("0.########",CultureInfo.InvariantCulture);}
        internal static bool Enabled(EffectLayer l){return l.IsCamera && (l.CameraSmoothing>0 || l.CameraWhitening>0);}
        static Process Pipe(string args,string working,bool reading) {
            var info=new ProcessStartInfo(EditorRender.Tool("ffmpeg"),"-nostdin -nostats -v error "+args){
                WorkingDirectory=working,UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,
                RedirectStandardOutput=reading,RedirectStandardInput=!reading
            };
            return Process.Start(info);
        }
        static void Stop(Process process) {
            if(!process.HasExited){process.Kill();process.WaitForExit();}
        }
        static bool Frame(Stream stream,byte[] bytes) {
            int offset=0;
            while(offset<bytes.Length) {
                int count=stream.Read(bytes,offset,bytes.Length-offset);
                if(count==0){if(offset>0)throw new EndOfStreamException();return false;}
                offset+=count;
            }
            return true;
        }
        // Analyze at the original frame times, independently of the edited layer's playback speed.
        static bool WriteMasks(string dir,string path,EffectLayer l,int sw,int sh,double seconds,Action<string> progress) {
            double shrink=Math.Min(1,320.0/Math.Max(sw,sh));
            int w=Math.Max(2,2*(int)Math.Round(sw*shrink/2)),h=Math.Max(2,2*(int)Math.Round(sh*shrink/2));
            var tracker=new CameraFaceMask();bool faceSeen=false;
            string decode="-ss "+N(l.SourceStart)+" -i "+EditorRender.Quote(l.File)+" -t "+N(seconds*l.Rate)+
                " -map 0:v:0 -vf fps=8:start_time=0:round=up,scale="+w+":"+h+" -pix_fmt gray -threads 1 -f rawvideo pipe:1";
            string encode="-y -f rawvideo -pix_fmt gray -s "+w+"x"+h+" -r 8 -i pipe:0 -c:v ffv1 -level 3 -threads 1 "+EditorRender.Quote(path);
            using(var reader=Pipe(decode,dir,true))using(var writer=Pipe(encode,dir,false)) {
                var decodeLog=reader.StandardError.ReadToEndAsync();var encodeLog=writer.StandardError.ReadToEndAsync();
                try {
                    var gray=new byte[w*h];int i=0;
                    using(var output=writer.StandardInput.BaseStream) {
                        while(Frame(reader.StandardOutput.BaseStream,gray)) {
                            if(i%8==0 && progress!=null)progress("摄像头人脸分析  "+N(i/8.0)+" / "+N(seconds*l.Rate)+" s");
                            var mask=tracker.Detect(gray,w,h,i/8.0);i++;
                            if(!faceSeen)faceSeen=Array.Exists(mask,p=>p!=0);
                            output.Write(mask,0,mask.Length);
                        }
                    }
                    reader.WaitForExit();writer.WaitForExit();
                    if(reader.ExitCode!=0 || writer.ExitCode!=0)throw new IOException("摄像头人脸分析失败。\n"+decodeLog.Result+encodeLog.Result);
                    return faceSeen;
                } finally {Stop(reader);Stop(writer);}
            }
        }
        static void SkinCube(string file) {
            if(File.Exists(file))return;
            const int size=32;
            using(var output=new StreamWriter(file,false,Encoding.ASCII)){
                output.WriteLine("LUT_3D_SIZE "+size);
                for(int b=0;b<size;b++)for(int g=0;g<size;g++)for(int r=0;r<size;r++){
                    string mask=N(CameraFaceMask.Skin(r/31.0,g/31.0,b/31.0));output.WriteLine(mask+" "+mask+" "+mask);
                }
            }
        }
        internal static string Apply(Graph graph,string item,string dir,EffectLayer layer,int width,int height,double seconds,string rate,Action<string> progress) {
            if(!Enabled(layer))return item;
            string masks=Path.Combine(dir,"faces"+graph.InputCount+".mkv");
            if(!WriteMasks(dir,masks,layer,width,height,seconds,progress))return item;
            string face=graph.Node("["+graph.AddInput(masks,false,rate)+":v]setpts=(PTS-STARTPTS)/"+N(layer.Rate)+",fps="+rate+
                ",scale="+width+":"+height+",format=gray");
            return Blend(graph,item,face,dir,layer.CameraSmoothing,layer.CameraWhitening);
        }
        internal static string Blend(Graph g,string item,string face,string dir,double smoothing,double whitening) {
            SkinCube(Path.Combine(dir,"skin.cube"));
            string suffix=g.Nodes.Count.ToString(CultureInfo.InvariantCulture);
            string raw="[beautyraw"+suffix+"]",baseFrame="[beautybase"+suffix+"]",skin="[beautyskin"+suffix+"]";
            string pixels="[beautypixels"+suffix+"]";
            g.Nodes.Add(item+"split"+baseFrame+pixels);
            g.Nodes.Add(pixels+"format=gbrp,split"+raw+skin);
            skin=g.Node(skin+"lut3d=file=skin.cube,extractplanes=r");
            var weight=g.Node(skin+face+"blend=all_mode=multiply,mergeplanes=0x000000:yuv444p,format=yuv420p");
            string adjusted=raw;
            if(smoothing>0) {
                string original="[beauOriginal"+suffix+"]",blur="[beauBlur"+suffix+"]";
                g.Nodes.Add(adjusted+"split"+original+blur);
                blur=g.Node(blur+"bilateral=sigmaS=2:sigmaR="+N(.025+smoothing*.075)+":planes=7");
                adjusted=g.Node(original+blur+"blend=all_mode=normal:all_opacity="+N(1-smoothing*.85));
            }
            if(whitening>0)adjusted=g.Node(adjusted+"curves=all='0/0 0.25/"+N(.25+.075*whitening)+" 0.5/"+N(.5+.10*whitening)+" 0.75/"+N(.75+.055*whitening)+" 1/1'");
            baseFrame=g.Node(baseFrame+"format=yuv420p");adjusted=g.Node(adjusted+"format=yuv420p");
            return g.Node(baseFrame+adjusted+weight+"maskedmerge");
        }
    }
}
