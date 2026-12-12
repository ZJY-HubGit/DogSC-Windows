using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace DogSC
{
    internal static class GeneratedAudio
    {
        const int SampleRate=44100;
        static List<Map> Sequence(string json)
        {
            var notes=Json.Codec.Deserialize<List<Map>>(json);
            if(notes==null||notes.Count==0||notes.Count>4096)throw new InvalidDataException("音符数量须在 1 到 4096 之间。");
            double total=0;
            foreach(var n in notes){
                double hz=n.Num("hz",-1),duration=n.Num("duration",-1),gain=n.Num("gain",.45);
                if(hz<0||hz>16000||duration<.01||duration>20||gain<0||gain>1)throw new InvalidDataException("音符的频率、时长或音量无效。");
                total+=duration;
            }
            if(total>900)throw new InvalidDataException("单段合成音乐最长 15 分钟。");
            return notes;
        }
        public static double Duration(string json){double t=0;foreach(var n in Sequence(json))t+=n.Num("duration");return t;}
        public static string Write(string json,string output)
        {
            return Write(json,output,System.Threading.CancellationToken.None);
        }
        internal static string Write(string json,string output,System.Threading.CancellationToken token)
        {
            var notes=Sequence(json);int samples=0;
            foreach(var note in notes)samples+=(int)Math.Round(note.Num("duration")*SampleRate);
            using(var b=new BinaryWriter(File.Create(output))){
                b.Write(Encoding.ASCII.GetBytes("RIFF"));b.Write(36+samples*2);b.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                b.Write(16);b.Write((short)1);b.Write((short)1);b.Write(SampleRate);b.Write(SampleRate*2);b.Write((short)2);b.Write((short)16);b.Write(Encoding.ASCII.GetBytes("data"));b.Write(samples*2);
                foreach(var n in notes){
                    int count=(int)Math.Round(n.Num("duration")*SampleRate);double freq=n.Num("hz"),amp=n.Num("gain",.45)*22000;
                    double phase=2*Math.PI*freq/SampleRate;
                    for(int i=0;i<count;i++){
                        if((i & 4095)==0)token.ThrowIfCancellationRequested();
                        double t=(double)i/SampleRate,envelope=Math.Min(1,i/(.009*SampleRate))*Math.Min(1,(count-1-i)/(.045*SampleRate))*(.45+.55*Math.Exp(-3*t));
                        double wave=.8*Math.Sin(phase*i)+.15*Math.Sin(phase*i*2)+.05*Math.Sin(phase*i*3);
                        b.Write((short)(amp*envelope*wave));
                    }
                }
            }
            return output;
        }
    }
}
