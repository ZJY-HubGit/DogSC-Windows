using System;
using System.Drawing;
using System.Windows.Forms;

namespace DogSC
{
    public partial class EditorForm
    {
        sealed class TrackCommand : ToolStripMenuItem
        {
            internal string Glyph;
            internal Func<bool> CanRun;
            internal bool StartsGroup;
        }

        CapturePopover trackActions;

        TrackCommand TrackItem(ToolStripMenuItem group,string label,string glyph,Keys shortcut,Action run,
            Func<bool> available=null,bool startsGroup=false)
        {
            var command=new TrackCommand{Text=label,Glyph=glyph,ShortcutKeys=shortcut,CanRun=available,StartsGroup=startsGroup};
            if(run!=null)command.Click+=delegate{Safe(run);};
            group.DropDownItems.Add(command);
            return command;
        }

        void ShowTrackActions(ToolStripMenuItem edit,Control anchor,Point? at)
        {
            if(trackActions!=null)trackActions.Close();
            var popup=new CapturePopover(294,PortPreferences.Dark,EditorDpi.Scale(anchor)){
                Name="TrackActionsMenu",AccessibleName="片段操作",AccessibleRole=AccessibleRole.MenuPopup,TopMost=false
            };
            trackActions=popup;
            popup.FormClosed+=delegate{if(trackActions==popup)trackActions=null;};
            var keys=new KeysConverter();
            foreach(TrackCommand cmd in edit.DropDownItems){
                if(cmd.StartsGroup)popup.Rule();
                var row=(CaptureChoice)popup.Row(cmd.Text,cmd.PerformClick,cmd.Checked,cmd.Glyph,cmd.CheckOnClick);
                row.Enabled=cmd.CanRun==null || cmd.CanRun();
                row.AccessibleRole=AccessibleRole.MenuItem;
                if(cmd.ShortcutKeys!=Keys.None)row.Shortcut=keys.ConvertToString(cmd.ShortcutKeys);
                if(cmd.CheckOnClick)row.AccessibleDescription=cmd.Checked?"已开启":"已关闭";
            }
            popup.Rule();
            ClipAction(popup,"将片段向前移动","arrowLeft",()=>MoveClip(-1),Current!=null && selected>0);
            ClipAction(popup,"将片段向后移动","arrowRight",()=>MoveClip(1),Current!=null && selected+1<project.Clips.Count);
            ClipAction(popup,"重新定位素材…","folder",Relink,Current!=null);
            if(at.HasValue)popup.ShowAtPoint(this,at.Value);
            else popup.ShowAt(this,anchor);
        }

        void ClipAction(CapturePopover popup,string label,string glyph,Action run,bool enabled){
            var row=popup.Row(label,()=>Safe(run),false,glyph);
            row.AccessibleRole=AccessibleRole.MenuItem;
            row.Enabled=enabled;
        }
    }
}
