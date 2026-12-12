using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DogSC
{
    // Port of v0.2.1 MotionSoundScore.swift. Voices and cue times use its 24 kHz source clock.
    internal static class MotionScore
    {
        const int Rate=24000;
        static readonly Dictionary<string,double[]> Voices=new Dictionary<string,double[]> {
            {"air",new[]{.23,235,80,1.1,.145}}, {"tap",new[]{.095,425,90,.24,.16}},
            {"step",new[]{.105,550,65,.12,.14}}, {"settle",new[]{.18,220,155,.16,.175}}, {"mark",new[]{.20,590,-34,.06,.15}}
        };
        public class Cue {public double at {get;set;} public double volume {get;set;} public string type {get;set;} }
        sealed class Event { public int Start; public short[] Audio; public double Gain; }
        static string Script(string html,string id)
        {
            var match=Regex.Match(html,@"<script\b[^>]*\bid\s*=\s*['""]"+id+@"['""][^>]*>([\s\S]*?)</script\s*>",RegexOptions.IgnoreCase);
            return match.Success?match.Groups[1].Value:null;
        }
        static short[] Voice(string type)
        {
            double[] v;if(!Voices.TryGetValue(type,out v)) throw new InvalidDataException("动效缺少音效采样 "+type);
            double[] body=new double[(int)(v[0]*Rate)];uint seed=1977;double phase=0,noise=0,peak=.001;
            for(int i=0;i<body.Length;i++)
            {
                double t=(double)i/Rate;
                seed=unchecked(seed*1664525+1013904223);noise+=.13*(seed/(double)uint.MaxValue*2-1-noise);
                phase+=2*Math.PI*(v[1]+v[2]*Math.Exp(-t/.025))/Rate;
                double attack=Math.Min(1,t/(type=="air"?.055:.006)),tail=Math.Min(1,(v[0]-t)/.015);
                double env=Math.Sin(attack*Math.PI/2)*tail*Math.Exp(-t/v[0]*(type=="air"?2.4:5.5));
                body[i]=env*((Math.Sin(phase)+.21*Math.Sin(phase*1.51)+.07*Math.Sin(phase*2.03))*(type=="air"?.14:.78)+noise*v[3]);
                peak=Math.Max(peak,Math.Abs(body[i]));
            }
            var stereo=new short[2*body.Length];double scale=v[4]/.65*32767/peak;
            for(int i=0;i<body.Length;i++)stereo[i*2]=stereo[i*2+1]=(short)Math.Round(body[i]*scale);
            return stereo;
        }
        static short[] Decode(string uri)
        {
            const string prefix="data:audio/wav;base64,";
            if(uri==null || !uri.StartsWith(prefix))throw new InvalidDataException("动效采样必须是内嵌 24 kHz PCM WAV。");
            byte[] bytes=Convert.FromBase64String(uri.Substring(prefix.Length));
            using(var stream=new MemoryStream(bytes))using(var b=new BinaryReader(stream))
            {
                if(bytes.Length<44 || Encoding.ASCII.GetString(bytes,0,4)!="RIFF" || Encoding.ASCII.GetString(bytes,8,4)!="WAVE")throw new InvalidDataException("动效 WAV 文件头无效。");
                int channels=0,size=0,offset=0;stream.Position=12;
                while(stream.Position+8<=stream.Length)
                {
                    string label=Encoding.ASCII.GetString(b.ReadBytes(4));int len=b.ReadInt32();long start=stream.Position;
                    if(len<0 || start+len>stream.Length)throw new InvalidDataException("动效 WAV 长度无效。");
                    if(label=="fmt ")
                    {
                        if(len<16 || b.ReadUInt16()!=1)throw new InvalidDataException("动效采样格式应为 PCM。");
                        channels=b.ReadUInt16();
                        if(b.ReadInt32()!=Rate || BitConverter.ToInt16(bytes,(int)start+14)!=16)throw new InvalidDataException("音效需要 24 kHz、16 位 PCM。");
                    }
                    if(label=="data"){offset=(int)start;size=len;}
                    stream.Position=start+len+(len%2);
                }
                if((channels!=1 && channels!=2)||size==0 || size%(channels*2)!=0)throw new InvalidDataException("动效采样声道或字节数无效。");
                var stereo=new short[size/channels];stream.Position=offset;
                for(int i=0;i<stereo.Length;i+=2) {stereo[i]=b.ReadInt16();stereo[i+1]=channels==1?stereo[i]:b.ReadInt16();}
                return stereo;
            }
        }
        internal static bool Write(string path,string output)
        {
            return Write(path,output,System.Threading.CancellationToken.None);
        }
        internal static bool Write(string path,string output,System.Threading.CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(Path.GetExtension(path).Equals(".riv",StringComparison.OrdinalIgnoreCase))return false;
            string html=File.ReadAllText(path), score=Script(html,"dogsc-sound");if(String.IsNullOrWhiteSpace(score))return false;
            var json=new JavaScriptSerializer{MaxJsonLength=Int32.MaxValue};
            var cues=json.Deserialize<List<Cue>>(score);if(cues==null || cues.Count==0)return false;
            if(cues.Count>1024)throw new InvalidDataException("动效音轨超出 1024 个提示。");
            var files=json.Deserialize<Dictionary<string,string>>(Script(html,"dogsc-samples")??"{}")??new Dictionary<string,string>();
            var bank=new Dictionary<string,short[]>();var events=new List<Event>();int length=0;
            foreach(var c in cues)
            {
                token.ThrowIfCancellationRequested();
                if(c==null || String.IsNullOrEmpty(c.type) || !(c.at>=0 && c.at<=3600 && c.volume>=0 && c.volume<=1.5))
                    throw new InvalidDataException("动效音效时间或音量无效。");
                short[] audio;if(!bank.TryGetValue(c.type,out audio)) {string data; audio=files.TryGetValue(c.type,out data)?Decode(data):Voice(c.type);bank.Add(c.type,audio);}
                var e=new Event{Start=2*(int)Math.Round(c.at*Rate),Audio=audio,Gain=c.volume*.65};events.Add(e);length=Math.Max(length,checked(e.Start+audio.Length));
            }
            using(var b=new BinaryWriter(File.Create(output)))
            {
                b.Write(Encoding.ASCII.GetBytes("RIFF"));b.Write(36+length*2);b.Write(Encoding.ASCII.GetBytes("WAVEfmt "));b.Write(16);
                b.Write((short)1);b.Write((short)2);b.Write(Rate);b.Write(Rate*4);b.Write((short)4);b.Write((short)16);
                b.Write(Encoding.ASCII.GetBytes("data"));b.Write(length*2);
                double[] block=new double[8192];var pcm=new byte[block.Length*2];
                for(int start=0;start<length;start+=block.Length)
                {
                    token.ThrowIfCancellationRequested();
                    int end=Math.Min(length,start+block.Length);Array.Clear(block,0,end-start);
                    foreach(var e in events)
                        for(int i=Math.Max(start,e.Start),limit=Math.Min(end,e.Start+e.Audio.Length);i<limit;i++)block[i-start]+=e.Audio[i-e.Start]*e.Gain;
                    for(int i=0;i<end-start;i++){int value=(int)Math.Max(-32768,Math.Min(32767,Math.Round(block[i])));pcm[i*2]=(byte)value;pcm[i*2+1]=(byte)(value>>8);}
                    b.Write(pcm,0,2*(end-start));
                }
            }
            return true;
        }
    }
}
