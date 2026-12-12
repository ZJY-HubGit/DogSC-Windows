using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DogSC
{
    internal sealed class LoopingWallpaper : Grid
    {
        readonly MediaElement media=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Manual,ScrubbingEnabled=true,IsMuted=true,Stretch=Stretch.UniformToFill};
        internal readonly Image Frame=new Image{Stretch=Stretch.Fill};
        bool ready,playing,desired;
        double position,last=Double.NaN;
        internal static bool IsVideo(string path){
            return !String.IsNullOrEmpty(path) && Array.IndexOf(new[]{".mp4",".mov",".m4v",".webm",".mkv",".avi",".wmv",".mts",".m2ts"},Path.GetExtension(path).ToLowerInvariant())>=0;
        }
        internal LoopingWallpaper(){
            IsHitTestVisible=false;ClipToBounds=true;Visibility=Visibility.Collapsed;Children.Add(media);Children.Add(Frame);
            media.MediaOpened+=delegate{ready=true;last=Double.NaN;Sync(position,desired);};
            media.MediaEnded+=delegate{last=Double.NaN;Sync(position,desired);};
            media.MediaFailed+=delegate{ready=false;media.Pause();};
        }
        internal void SetSource(string path){
            media.Close();media.Source=null;Frame.Source=null;ready=playing=desired=false;position=0;last=Double.NaN;
            Visibility=IsVideo(path)?Visibility.Visible:Visibility.Collapsed;
            if(Visibility==Visibility.Visible){media.Source=new Uri(path);media.Play();media.Pause();}
        }
        internal void Sync(double seconds,bool play){
            position=seconds;desired=play;if(!ready||!media.NaturalDuration.HasTimeSpan)return;
            double d=media.NaturalDuration.TimeSpan.TotalSeconds;if(d<=0)return;
            double at=Math.Max(0,seconds)%d;
            if(Double.IsNaN(last)||Math.Abs(at-media.Position.TotalSeconds)>(play?.20:.025)||playing!=play)
                media.Position=TimeSpan.FromSeconds(at);
            if(Double.IsNaN(last)||playing!=play){if(play)media.Play();else media.Pause();}
            last=at;playing=play;
        }
    }
}
