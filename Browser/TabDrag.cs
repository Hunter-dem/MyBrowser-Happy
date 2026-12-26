using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Zatmenie;
public partial class MainWindow {
    // All tabs in a given strip have the same size. Cache their range once on press.
    sealed class TabDrag(Tab tab,StackPanel group,ScrollViewer view,int first,int index,Point start,double grab){
        public readonly Tab Tab=tab;
        public readonly StackPanel Group=group;
        public readonly ScrollViewer View=view;
        public readonly int First=first,Origin=index,Last=first+group.Children.Count-1;
        public readonly Point Start=start;
        public readonly double Grab=grab;
        public Point Screen;
        public MainWindow? Destination;
        public TabFloat? Preview;
        public int Slot;
        public bool Outside,Dirty;
        public double Left,Right,Step;
        public int Target=index;
        public bool Moving;
    }
    TabDrag? drag;


    void EnableTabDragging(){
        void Wire(StackPanel group,ScrollViewer view){
            group.MouseMove+=(_,e)=>{
                if(drag?.Group!=group)return;
                if(e.LeftButton!=MouseButtonState.Pressed){FinishDrag(false);return;}
                if(!drag.Moving)MoveDrag(true);
                else drag.Dirty=true;
                e.Handled=true;
            };
            group.PreviewMouseLeftButtonUp+=(_,e)=>{
                if(drag?.Group!=group)return;
                e.Handled=true;
                MoveDrag(false);
                FinishDrag(true);
            };
            group.LostMouseCapture+=(_,_)=>{
                if(drag?.Group==group&&!group.IsMouseCaptured)FinishDrag(false);
            };
            view.ScrollChanged+=(_,_)=>{
                if(drag is {Moving:true} d&&d.View==view)d.Dirty=true;
            };
        }
        Wire(Strip,TabScroll);
        Wire(PinnedStrip,PinnedScroll);
        Deactivated+=(_,_)=>FinishDrag(false);
        SizeChanged+=(_,_)=>FinishDrag(false);
        Closing+=(_,_)=>FinishDrag(false);
    }

    void StartDrag(Tab t,MouseButtonEventArgs e){
        FinishDrag(false);
        if(t.Dead||t.P!=profile)return;
        var group=TabGroup(t);
        var view=t.Pinned?PinnedScroll:TabScroll;
        int index=t.P.Tabs.IndexOf(t);
        int first=t.Pinned?0:PinnedStrip.Children.Count;
        var start=e.GetPosition(view);
        double grab=e.GetPosition(t.Frame).X;
        if(!group.CaptureMouse()){if(Active!=t)SelectTab(t);return;}
        drag=new TabDrag(t,group,view,first,index,start,grab);
    }

    void DrawDragFrame(object? sender,EventArgs args){
        if(drag is not {Moving:true} d)return;
        if(!d.Dirty&&d.Destination==null)return;
        d.Dirty=false;
        MoveDrag(true);
    }

    static double Slot(Tab t)=>VisualTreeHelper.GetOffset(t.Frame).X;
    static TranslateTransform Shift(Tab t)=>(TranslateTransform)t.Frame.RenderTransform;
    static void Slide(Tab tab,double to,bool animate){
        var shift=Shift(tab);
        var from=shift.X;
        if(shift.HasAnimatedProperties)shift.BeginAnimation(TranslateTransform.XProperty,null);
        shift.X=to;
        if(animate&&SystemParameters.ClientAreaAnimation&&Math.Abs(from-to)>.5)
            shift.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(from,to,Ms(132)){
                    EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},
                    FillBehavior=FillBehavior.Stop
                });
    }

    void MoveDrag(bool scroll){
        if(drag is not {} d)return;
        var t=d.Tab;
        var tabs=t.P.Tabs;
        if(t.Dead||t.P!=profile||!d.Group.IsMouseCaptured||d.Origin<0||
           d.Last>=tabs.Count||tabs[d.Origin]!=t){FinishDrag(false);return;}
        if(!GetCursorPos(out var cursor))return;
        d.Screen=new Point(cursor.x,cursor.y);
        var pos=d.View.PointFromScreen(d.Screen);
        double pointer=pos.X;
        if(!d.Moving){
            if(Math.Abs(pointer-d.Start.X)<SystemParameters.MinimumHorizontalDragDistance&&
               Math.Abs(pos.Y-d.Start.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            d.Moving=true;
            CompositionTarget.Rendering+=DrawDragFrame;
            d.Left=Slot(tabs[d.First]);
            d.Right=Slot(tabs[d.Last]);
            if(d.First!=d.Last)d.Step=(d.Right-d.Left)/(d.Last-d.First);
            Panel.SetZIndex(t.Frame,10);
            t.Frame.Background=TabInHand;
            ToolTipService.SetIsEnabled(t.Frame,false);
            Slide(t,0,false);
        }

        var strip=TopStrip.PointFromScreen(d.Screen);
        double slack=d.Outside?4:18;
        bool outside=strip.Y < -slack||strip.Y>TopStrip.ActualHeight+slack||
                     strip.X < -slack||strip.X>TopStrip.ActualWidth+slack;
        var dest=outside||d.Outside?DropWindow(t,d.Screen):null;
        if(dest!=d.Destination){
            d.Destination?.HideMark();
            d.Destination=dest;
        }
        if(outside||dest!=null){
            if(!d.Outside){
                d.Outside=true;
                ResetStrip(d,false);
                d.Target=d.Origin;
                t.Frame.Opacity=.32;
                if(scroll){
                    try{
                        var preview=new TabFloat(t,d.Screen,d.Grab);
                        if(drag!=d){preview.Close();return;}
                        d.Preview=preview;
                    }catch(Exception ex){Note(t,"ОШИБКА","Превью · "+BrowserLog.Error(ex));}
                }
            }
            if(dest!=null)d.Slot=dest.MarkSlot(t,d.Screen,scroll);
            d.Preview?.Follow(d.Screen,dest!=null);
            return;
        }
        if(d.Outside){
            d.Outside=false;
            d.Preview?.Close();d.Preview=null;
            t.Frame.Opacity=1;
        }
        if(d.Step<=0)return;
        double offset=d.View.HorizontalOffset;
        if(scroll&&d.View.ScrollableWidth>0)EdgeScroll(d.View,pointer);
        double x=Math.Clamp(pointer+offset-d.Grab,d.Left,d.Right);
        Shift(t).X=x-Slot(t);
        int target=Math.Clamp(d.First+(int)Math.Round((x-d.Left)/d.Step),d.First,d.Last);
        if(target==d.Target)return;
        int first=Math.Min(d.Target,target),last=Math.Max(d.Target,target);
        for(int i=first;i<=last;i++){
            if(i==d.Origin)continue;
            int neighbor=i;
            if(i>d.Origin&&i<=target)neighbor--;
            else if(i<d.Origin&&i>=target)neighbor++;
            Slide(tabs[i],Slot(tabs[neighbor])-Slot(tabs[i]),true);
        }
        d.Target=target;
    }

    static void EdgeScroll(ScrollViewer view,double pointer){
        double edge=Math.Min(38,view.ViewportWidth*.25);
        double distance=pointer<edge?pointer-edge:Math.Max(0,pointer-view.ViewportWidth+edge);
        double next=Math.Clamp(view.HorizontalOffset+Math.Clamp(distance*.55,-18,18),0,view.ScrollableWidth);
        if(next!=view.HorizontalOffset)view.ScrollToHorizontalOffset(next);
    }
    static void ResetStrip(TabDrag d,bool easeHeld){
        var tabs=d.Tab.P.Tabs;
        int first=Math.Min(d.Origin,d.Target),last=Math.Max(d.Origin,d.Target);
        for(int i=first;i<=last&&i<tabs.Count;i++)Slide(tabs[i],0,easeHeld||tabs[i]!=d.Tab);
    }
    void FinishDrag(bool drop){
        if(drag is not {} d)return;
        drag=null;
        if(d.Moving)CompositionTarget.Rendering-=DrawDragFrame;
        d.Destination?.HideMark();
        d.Preview?.Close();
        if(d.Group.IsMouseCaptured)d.Group.ReleaseMouseCapture();
        var t=d.Tab;
        if(!d.Moving){
            if(drop&&t!=Active&&!t.Dead&&profile==t.P)SelectTab(t);
            return;
        }
        var tabs=t.P.Tabs;
        t.Frame.Opacity=1;
        ToolTipService.SetIsEnabled(t.Frame,true);
        Panel.SetZIndex(t.Frame,0);
        t.Frame.Background=Active==t?TabSelected:TabIdle;
        if(d.Outside){
            if(drop){
                if(d.Destination is {} dest)Transfer(t,dest,d.Slot);
                else Detach(t,d.Screen,d.Grab);
            }
            return;
        }
        int old=d.Origin-d.First,next=d.Target-d.First;
        bool reorder=drop&&old!=next&&profile==t.P&&!t.Dead&&d.Target<tabs.Count&&
            tabs[d.Origin]==t&&d.Group.Children.IndexOf(t.Frame)==old;
        int first=Math.Min(d.Origin,d.Target),last=Math.Max(d.Origin,d.Target);
        if(!reorder){
            ResetStrip(d,true);
            return;
        }
        // Keep every moving neighbour at its on-screen position across the
        // single layout change, even if mouse-up interrupts an animation.
        for(int i=first;i<=last;i++){
            int nextIndex=i==d.Origin?d.Target:i+(d.Target>d.Origin?-1:1);
            Slide(tabs[i],Slot(tabs[i])+Shift(tabs[i]).X-Slot(tabs[nextIndex]),false);
        }
        tabs.RemoveAt(d.Origin);
        tabs.Insert(d.Target,t);
        d.Group.Children.RemoveAt(old);
        d.Group.Children.Insert(next,t.Frame);
        for(int i=first;i<=last;i++)Slide(tabs[i],0,true);
        Remember(t.P);
        Note(t,"ВКЛАДКА",$"Перемещение · {d.Origin+1} → {d.Target+1}");
        RevealAfterMove(t);
    }
}
