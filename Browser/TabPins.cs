using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Zatmenie;
public partial class MainWindow {
    const double PinnedWidth=42;
    static readonly Brush TabIdle=Paint("#101014"),TabHover=Paint("#24242A"),
        TabSelected=Paint("#212127"),TabInHand=Paint("#343642"),PinAccent=Paint("#9CA9D8");

    StackPanel TabGroup(Tab t)=>t.Pinned?PinnedStrip:Strip;

    static void StylePin(Tab t,bool pin){
        t.Pinned=pin;
        t.Text.Visibility=t.CloseButton.Visibility=pin?Visibility.Collapsed:Visibility.Visible;
        t.Frame.Padding=pin?new Thickness(13,0,13,0):new Thickness(12,0,4,0);
        t.Frame.BorderBrush=pin?PinAccent:null;
        t.Frame.BorderThickness=pin?new Thickness(0,0,0,2):new Thickness(0);
        t.TabMark.Margin=pin?new Thickness(0):new Thickness(0,0,9,0);
        t.Frame.ToolTip=t.Text.Text;
    }

    void TogglePin(Tab t){
        if(t.Dead||t.P!=profile)return;
        FinishDrag(false);
        var tabs=t.P.Tabs;
        TabGroup(t).Children.Remove(t.Frame);
        tabs.Remove(t);
        int boundary=PinnedStrip.Children.Count;
        StylePin(t,!t.Pinned);
        tabs.Insert(boundary,t);
        TabGroup(t).Children.Insert(t.Pinned?boundary:0,t.Frame);
        Fit();
        Remember(t.P);
        Note(t,"ВКЛАДКА",t.Pinned?"Закреплена":"Откреплена");
        RevealAfterMove(t);
    }

    void RevealAfterMove(Tab t){
        _=Dispatcher.InvokeAsync(()=>{
            if(!quitting&&profile==t.P&&drag==null&&!t.Dead)t.Frame.BringIntoView();
        },DispatcherPriority.Loaded);
    }

    void TabMenu(Tab t){
        if(t.Dead||t.P!=profile||drag!=null)return;
        var menu=new ContextMenu{Template=(ControlTemplate)FindResource("BrowserMenu"),
            PlacementTarget=t.Frame,Placement=PlacementMode.MousePoint,Background=Paint("#1C1C22"),
            Foreground=Brushes.White,BorderBrush=Paint("#383940"),Padding=new Thickness(5),MinWidth=206};
        void Entry(string title,Action action){
            var item=new MenuItem{Header=title,Style=(Style)FindResource(typeof(MenuItem))};
            item.Click+=(_,_)=>{if(!t.Dead&&t.P==profile)action();};
            menu.Items.Add(item);
        }
        Entry(t.Pinned?"Открепить вкладку":"Закрепить вкладку",()=>TogglePin(t));
        if(t.P.Tabs.Count>1)Entry("В отдельное окно",()=>Detach(t,PointToScreen(new Point(230,110)),74));
        if(OtherBrowser(t) is {} other)Entry("Перенести в другое окно",()=>Transfer(t,other,int.MaxValue));
        Entry("Закрыть вкладку",()=>CloseTab(t));
        menu.IsOpen=true;
    }
}
