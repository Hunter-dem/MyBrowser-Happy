using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Zatmenie;
internal sealed class LogWindow:Window {
    readonly BrowserLog log;
    readonly ObservableCollection<string> rows;
    readonly ListBox list=new();
    readonly TextBox search=new();
    readonly CheckBox errors=new(){Content="Только ошибки",VerticalAlignment=VerticalAlignment.Center,Foreground=Brushes.White,Margin=new Thickness(14,0,14,0)};
    readonly CheckBox follow=new(){Content="Следить за новыми",IsChecked=true,VerticalAlignment=VerticalAlignment.Center,Foreground=Brushes.White};
    readonly TextBlock status=new(){Foreground=Brushes.LightGray,VerticalAlignment=VerticalAlignment.Center};
    static Brush ColorOf(string hex)=>(Brush)new BrushConverter().ConvertFromString(hex)!;
    public LogWindow(BrowserLog source,string name){
        log=source;
        Title="Затмение · Журнал — "+name;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=1000;Height=590;MinWidth=720;MinHeight=350;
        Background=ColorOf("#101014");Foreground=Brushes.White;FontFamily=new FontFamily("Segoe UI");FontSize=14;
        var root=new DockPanel{Margin=new Thickness(18)};
        Content=root;
        var head=new DockPanel{Margin=new Thickness(0,0,0,14)};
        DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        var nameplate=new TextBlock{Text="Журнал",FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,18,0)};
        head.Children.Add(nameplate);DockPanel.SetDock(follow,Dock.Right);head.Children.Add(follow);
        DockPanel.SetDock(errors,Dock.Right);head.Children.Add(errors);
        search.Background=ColorOf("#1E1F26");search.Foreground=Brushes.White;search.CaretBrush=Brushes.White;
        search.BorderBrush=ColorOf("#42434D");search.Padding=new Thickness(10,6,10,6);search.ToolTip="Фильтр по сайту или событию";
        search.VerticalContentAlignment=VerticalAlignment.Center;
        head.Children.Add(new TextBlock{Text="Поиск",Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center});
        head.Children.Add(search);
        var foot=new DockPanel{Margin=new Thickness(0,14,0,0)};
        DockPanel.SetDock(foot,Dock.Bottom);root.Children.Add(foot);
        void ActionButton(string text,Action action){
            var b=new Button{Content=text,Padding=new Thickness(14,7,14,7),Background=ColorOf("#292C37"),Foreground=Brushes.White,BorderThickness=new Thickness(0),Margin=new Thickness(10,0,0,0)};
            b.Click+=(_,_)=>action();DockPanel.SetDock(b,Dock.Right);foot.Children.Add(b);
        }
        ActionButton("Сохранить…",Save);ActionButton("Копировать",Copy);
        foot.Children.Add(status);
        list.Background=ColorOf("#08090C");list.Foreground=ColorOf("#D7D9E7");list.BorderBrush=ColorOf("#30313A");
        list.FontFamily=new FontFamily("Consolas");list.FontSize=13;list.Padding=new Thickness(9);
        list.SelectionMode=SelectionMode.Extended;
        VirtualizingPanel.SetIsVirtualizing(list,true);
        VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        root.Children.Add(list);
        rows=new(log.Read());
        list.ItemsSource=rows;
        list.Items.Filter=o=>Matches((string)o);
        search.TextChanged+=(_,_)=>Filter();errors.Click+=(_,_)=>Filter();follow.Click+=(_,_)=>Tail();
        log.Added+=Append;
        Closed+=(_,_)=>log.Added-=Append;
        Loaded+=(_,_)=>{Filter();search.Focus();};
    }
    bool Matches(string line)=>line.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)&&
        (errors.IsChecked!=true||line.Contains("ОШИБКА")||line.Contains("СБОЙ"));
    void Append(string line){
        if(!Dispatcher.CheckAccess()){
            if(!Dispatcher.HasShutdownStarted)_=Dispatcher.InvokeAsync(()=>Append(line));
            return;
        }
        if(!IsVisible)return;
        rows.Add(line);
        if(rows.Count>25000)rows.RemoveAt(0);
        Tail();
    }
    void Filter(){list.Items.Refresh();Tail();}
    void Tail(){
        status.Text=$"{list.Items.Count} записей · Локально · Время системы";
        if(follow.IsChecked==true&&list.Items.Count>0)list.ScrollIntoView(list.Items[list.Items.Count-1]);
    }
    void Copy(){
        var lines=list.SelectedItems.Count>0?list.SelectedItems.Cast<string>():list.Items.Cast<string>();
        var text=string.Join(Environment.NewLine,lines);
        if(text.Length==0)return;
        try{Clipboard.SetText(text);status.Text="Скопировано";}
        catch(COMException){status.Text="Буфер обмена занят";}
    }
    void Save(){
        var dialog=new SaveFileDialog{FileName=$"Zatmenie-{DateTime.Now:yyyyMMdd-HHmmss}.txt",Filter="Текстовый файл|*.txt"};
        if(dialog.ShowDialog(this)!=true)return;
        try{File.WriteAllLines(dialog.FileName,list.Items.Cast<string>());status.Text="Журнал сохранён";}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){status.Text="Не удалось сохранить файл";}
    }
}
