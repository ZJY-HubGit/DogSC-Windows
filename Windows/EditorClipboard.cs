using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DogSC
{
    public partial class EditorForm
    {
        static EffectLayer copiedLayer;
        static EffectMove copiedMove;
        static EffectMove CloneMove(EffectMove m)
        {
            return new EffectMove { Start=m.Start,Duration=m.Duration,Zoom=m.Zoom,X=m.X,Y=m.Y,Ease=m.Ease };
        }
        object ChooseEffect(string title, Func<object,bool> accept)
        {
            var choices = new List<object>();
            choices.AddRange(project.Effects.Layers.Where(l=>l.Start<=position && (l.Duration<=0 || position<l.Start+l.Duration)).Cast<object>());
            choices.AddRange(project.Effects.Moves.Where(m=>m.Start<=position && position<m.Start+m.Duration).Cast<object>());
            choices=choices.Where(accept).ToList();
            if(choices.Count==0){status.Text="播放头位置没有符合条件的效果。";return null;}
            if(choices.Count==1)return choices[0];
            using(var f=new Form {Text=title,Size=new Size(450,280),StartPosition=FormStartPosition.CenterParent,Font=Font}) {
                var list=new ListBox {Dock=DockStyle.Fill};list.Items.AddRange(choices.ToArray());list.SelectedIndex=choices.Count-1;
                var select=new Button {Text="选择",Dock=DockStyle.Bottom,DialogResult=DialogResult.OK};
                list.DoubleClick+=delegate {if(list.SelectedItem!=null)f.DialogResult=DialogResult.OK;};
                f.Controls.Add(list);f.Controls.Add(select);f.AcceptButton=select;
                return f.ShowDialog(this)==DialogResult.OK?list.SelectedItem:null;
            }
        }
        void CopyEffect()
        {
            Stop();object source=ChooseEffect("选择要复制的效果",o=>true);
            if(source==null)return;
            copiedLayer=source is EffectLayer?EditorAttachment.CloneLayer((EffectLayer)source):null;
            copiedMove=source is EffectMove?CloneMove((EffectMove)source):null;
            status.Text="已复制效果。将播放头移到目标位置后按 Ctrl+V。";
        }
        void PasteEffect(bool attributesOnly)
        {
            if(copiedLayer==null && copiedMove==null){status.Text="先在播放头位置复制一个效果。";return;}
            if(project.Clips.Count==0 || position>=project.Duration){status.Text="将播放头移到项目范围内。";return;}
            Stop();string before=project.Serialize();
            if(copiedMove!=null){
                var m=CloneMove(copiedMove);
                if(attributesOnly){
                    var other=ChooseEffect("选择接收属性的运镜",o=>o is EffectMove) as EffectMove;if(other==null)return;
                    other.Zoom=m.Zoom;other.X=m.X;other.Y=m.Y;other.Ease=m.Ease;
                }else{m.Start=position;project.Effects.Moves.Add(m);}
            }else{
                var l=EditorAttachment.CloneLayer(copiedLayer);
                if(attributesOnly){
                    var other=ChooseEffect("选择接收属性的同类效果",o=>o is EffectLayer && ((EffectLayer)o).Type==l.Type) as EffectLayer;
                    if(other==null)return;
                    l.Id=other.Id;l.File=other.File;l.Start=other.Start;l.Duration=other.Duration;l.SourceStart=other.SourceStart;
                    project.Effects.Layers[project.Effects.Layers.IndexOf(other)]=l;
                }else{l.Id=Guid.NewGuid().ToString("N");l.Start=position;project.Effects.Layers.Add(l);}
            }
            Push(before);RefreshTimeline(position);
        }
    }
}
