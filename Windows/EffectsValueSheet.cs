using System;
using System.Windows;
using System.Windows.Controls;

namespace DogSC
{
    internal sealed class EffectsValueSheet:MacSheet
    {
        readonly TextBox field;
        internal string Value { get { return field.Text; } }
        internal EffectsValueSheet(string title,string value,Func<string,bool> valid=null,bool multiline=false)
            :base(title,multiline?420:285,multiline?265:152)
        {
            var body=new StackPanel{Margin=new Thickness(16,13,16,12)};
            Frame.Child=body;
            var heading=Label(title,14,true);
            body.Children.Add(heading);MoveArea(heading);
            field=new TextBox{Text=value??"",FontFamily=MacUi.WpfFont,FontSize=13,AcceptsReturn=multiline,TextWrapping=TextWrapping.Wrap,
                BorderThickness=new Thickness(0),Background=Fill,Foreground=Ink,VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled,
                Padding=new Thickness(7,4,7,4),MinHeight=multiline?134:28};
            body.Children.Add(new Border{Margin=new Thickness(0,11,0,13),CornerRadius=new CornerRadius(7),Padding=new Thickness(2),
                BorderBrush=Line,BorderThickness=new Thickness(1),Background=Fill,Child=field});
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            var cancel=ActionButton("取消",Close);cancel.Margin=new Thickness(0,0,6,0);
            var save=ActionButton("应用",()=>DialogResult=true,true);save.IsDefault=!multiline;
            if(valid!=null){save.IsEnabled=valid(Value);field.TextChanged+=delegate{save.IsEnabled=valid(Value);};}
            buttons.Children.Add(cancel);buttons.Children.Add(save);body.Children.Add(buttons);
            Loaded+=delegate{field.Focus();if(!multiline)field.SelectAll();};
        }
    }
}
