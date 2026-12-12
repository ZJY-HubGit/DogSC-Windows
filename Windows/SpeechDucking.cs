using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DogSC
{
    internal sealed class SpeechDucking
    {
        const double Ramp=.25;
        readonly List<double[]> spans=new List<double[]>();
        internal SpeechDucking(EffectLayer layer,double end,IEnumerable<double[]> cues){
            double fade=Math.Min(layer.Fade,Math.Max(0,(end-layer.Start)/2));
            foreach(var cue in cues.OrderBy(c=>c[0])){
                double a=Math.Max(layer.Start+fade,cue[0]-Ramp),b=Math.Min(end-fade,cue[1]+Ramp);
                if(b-a<=2*Ramp)continue;
                if(spans.Count>0&&a<=spans[spans.Count-1][1])spans[spans.Count-1][1]=Math.Max(b,spans[spans.Count-1][1]);
                else spans.Add(new[]{a,b});
            }
        }
        internal bool Active{get{return spans.Count>0;}}
        internal double Gain(double time){
            int lo=0,hi=spans.Count;while(lo<hi){int mid=lo+(hi-lo)/2;if(spans[mid][0]<=time)lo=mid+1;else hi=mid;}
            if(lo==0)return 1;var span=spans[lo-1];
            double depth=Math.Max(0,Math.Min(1,Math.Min((time-span[0])/Ramp,(span[1]-time)/Ramp)));
            return 1-.7*depth;
        }
        internal void WriteGain(string path,double duration){
            const int rate=200;int count=checked((int)Math.Ceiling(duration*rate)+2);
            using(var output=new BinaryWriter(File.Create(path))){
                output.Write(Encoding.ASCII.GetBytes("RIFF"));output.Write(36+count*2);output.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                output.Write(16);output.Write((short)1);output.Write((short)1);output.Write(rate);output.Write(rate*2);output.Write((short)2);output.Write((short)16);
                output.Write(Encoding.ASCII.GetBytes("data"));output.Write(count*2);
                for(int i=0;i<count;i++)output.Write((short)Math.Round(32767*Gain((double)i/rate)));
            }
        }
    }
}
