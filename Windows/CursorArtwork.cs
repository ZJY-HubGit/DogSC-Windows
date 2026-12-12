using System;
using System.Drawing;
using System.Globalization;

namespace DogSC
{
    internal static class CursorArtwork
    {
        internal static CursorShape FromAsset(string name){
            switch(name){
                case "system.pointing-hand":case "指向手势":return CursorShape.指向手势;
                case "system.crosshair":case "十字准星":return CursorShape.十字指针;
                case "system.ibeam":return CursorShape.文本光标;
                case "system.open-hand":return CursorShape.张手;
                case "system.closed-hand":return CursorShape.握拳;
                case "system.not-allowed":return CursorShape.禁止;
                case "system.touch-dot":return CursorShape.触控圆点;
                case "system.hidden":case "隐藏":return CursorShape.隐藏;
                case "system.automatic":return CursorShape.自动;
                default:return CursorShape.白色箭头;
            }
        }
        internal static string Path(CursorShape shape){
            switch(shape){
                case CursorShape.十字指针:return "m -11 -2 l -2 -2 -2 -11 2 -11 2 -2 11 -2 11 2 2 2 2 11 -2 11 -2 2 -11 2";
                case CursorShape.文本光标:return "m -5 -12 l -1 -12 0 -10 1 -12 5 -12 5 -10 2 -10 1 -8 1 9 3 11 5 11 5 13 1 13 0 11 -1 13 -5 13 -5 11 -3 11 -1 9 -1 -8 -2 -10 -5 -10";
                case CursorShape.指向手势:return "m 0 0 b 0 -3 4 -3 4 0 l 4 10 b 5 7 8 7 9 10 b 10 8 13 8 14 11 b 16 9 18 10 18 13 l 18 20 15 28 3 28 -3 19 -7 14 b -8 10 -5 9 -2 12 l 0 14";
                case CursorShape.张手:return "m -9 -3 l -10 -12 b -10 -15 -6 -15 -6 -12 l -4 -5 -5 -16 b -5 -18 -1 -19 0 -16 l 1 -5 2 -16 b 3 -19 6 -18 6 -15 l 5 -4 8 -12 b 10 -15 13 -13 12 -10 l 10 1 7 12 -5 13 -9 7 -16 -1 b -17 -4 -15 -6 -12 -5";
                case CursorShape.握拳:return "m -10 -3 l -9 -8 b -8 -11 -5 -10 -4 -8 b -2 -11 1 -11 2 -8 b 5 -11 8 -10 8 -7 b 12 -9 14 -6 13 -2 l 11 6 7 12 -6 12 -11 6 -14 1 b -16 -3 -13 -6 -10 -3";
                case CursorShape.触控圆点:return "m -7 0 b -7 -9 7 -9 7 0 b 7 9 -7 9 -7 0";
                case CursorShape.禁止:return "m -13 0 b -13 -17 13 -17 13 0 b 13 17 -13 17 -13 0 m -8 -5 b -14 9 4 13 7 8 l -8 -5 m 8 5 b 14 -9 -4 -13 -7 -8 l 8 5";
                default:return "m 0 0 l 2 25 8 19 13 29 17 27 12 17 21 16";
            }
        }
        internal static double Duration(PointerClick style){switch(style){case PointerClick.柔和光晕:return .32;case PointerClick.弹性双环:return .38;case PointerClick.聚焦微闪:return .22;default:return .36;}}
        internal static Color ColorOf(EffectsSettings s){Color c;try{c=ColorTranslator.FromHtml(s==null?"":s.PointerClickColor);}catch(Exception){c=Color.Empty;}return c.IsEmpty?Color.FromArgb(255,225,72):c;}
        internal static string AssClick(PointerClick style,int r,double x,double y,EffectsSettings s){
            var c=ColorOf(s);var inv=CultureInfo.InvariantCulture;string color=c.B.ToString("X2")+c.G.ToString("X2")+c.R.ToString("X2");
            string alpha=((int)(255*(1-Math.Max(.05,Math.Min(1,s==null?.8:s.PointerClickOpacity))))).ToString("X2");
            int ms=(int)(1000*Duration(style));string path=String.Format(inv,"m {0} 0 b {1} 0 {2} {3} {2} {0} b {2} {1} {1} {2} {0} {2} b {3} {2} 0 {1} 0 {0} b 0 {3} {3} 0 {0} 0",r,(int)(1.55*r),2*r,(int)(.45*r));
            bool glow=style==PointerClick.柔和光晕,burst=style==PointerClick.聚焦微闪;
            if(burst)path=String.Format(inv,"m {0} 0 l {1} {1} {2} {0} {1} {3} {0} {2} {3} {3} 0 {0} {3} {1}",r,(int)(r*1.18),2*r,(int)(r*.82));
            return String.Format(inv,@"{{\an5\pos({0:0},{1:0})\1c&H{2}&\3c&H{2}&\1a&H{3}&\3a&H{4}&\bord{5}\blur{6}\fscx35\fscy35\t(0,{7},\fscx120\fscy120)\fad(12,{8})\p1}}",x,y,color,glow||burst?alpha:"FF",alpha,glow?1:burst?1:2,glow?3:0,ms-20,ms-65)+path;
        }
    }
}
