using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Zatmenie;
public partial class MainWindow {
    Tab? beamOwner;
    static TimeSpan Ms(int value)=>TimeSpan.FromMilliseconds(value);

    static Grid TabIcon(Tab t){
        var box=new Grid{Width=16,Height=16,Margin=new Thickness(0,0,9,0)};
        box.Children.Add(t.Picture);
        var ring=new Grid{Visibility=Visibility.Collapsed,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new RotateTransform()};
        ring.Children.Add(new Ellipse{Margin=new Thickness(1.5),Stroke=Paint("#443B405C"),StrokeThickness=1.8});
        ring.Children.Add(new Path{
            Data=Geometry.Parse("M 2.37,11.25 A 6.5,6.5 0 1 1 14.5,8"),
            Stroke=new LinearGradientBrush(Paint("#66859EDF").Color,Colors.White,0),
            StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round
        });
        t.Ring=ring;
        box.Children.Add(ring);
        return box;
    }

    static void SetRing(Tab t,bool force=false){
        bool on=t.Busy&&!t.Dead&&t.Page=="web";
        if(!force&&on==(t.Ring.Visibility==Visibility.Visible))return;
        t.Ring.Visibility=on?Visibility.Visible:Visibility.Collapsed;
        t.Picture.Visibility=on?Visibility.Collapsed:Visibility.Visible;
        var spin=(RotateTransform)t.Ring.RenderTransform;
        spin.BeginAnimation(RotateTransform.AngleProperty,on&&SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(0,360,Ms(1000)){RepeatBehavior=RepeatBehavior.Forever}:null);
    }

    void MotionChanged(object? sender,PropertyChangedEventArgs e){
        if(e.PropertyName!=nameof(SystemParameters.ClientAreaAnimation)||quitting)return;
        foreach(var p in profiles.Values)foreach(var t in p.Tabs)SetRing(t,true);
        ClearBeam();
        SyncBeam();
    }

    void ResizeBeam(object sender,SizeChangedEventArgs e){
        if(e.WidthChanged&&beamOwner!=null)Sweep();
    }

    void Sweep(){
        double width=LoadStrip.ActualWidth;
        if(width<=0||!SystemParameters.ClientAreaAnimation)return;
        BeamOffset.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-width,width*.68,Ms(1800)){RepeatBehavior=RepeatBehavior.Forever});
    }

    static void FadeTo(UIElement item,double target,int duration){
        double from=item.Opacity;
        item.Opacity=target;
        item.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(from,target,Ms(duration)){FillBehavior=FillBehavior.Stop});
    }

    void ClearBeam(){
        beamOwner=null;
        BeamOffset.BeginAnimation(TranslateTransform.XProperty,null);
        LoadStrip.BeginAnimation(OpacityProperty,null);
        FinishLine.BeginAnimation(OpacityProperty,null);
        LoadStrip.Opacity=FinishLine.Opacity=0;
    }

    void SyncBeam(){
        var t=Active;
        if(t is not {Busy:true,Page:"web",Dead:false}||full||WindowState==WindowState.Minimized){
            ClearBeam();
            return;
        }
        if(beamOwner==t)return;
        ClearBeam();
        beamOwner=t;
        if(SystemParameters.ClientAreaAnimation){
            Sweep();
            FadeTo(LoadStrip,1,160);
        }else FadeTo(FinishLine,.48,160);
    }

    void BeginLoading(Tab t,ulong? id){
        t.Navigation=id;
        t.Busy=true;
        SetRing(t);
        if(t==Active)SyncBeam();
    }

    void EndLoading(Tab t,bool success){
        t.Busy=false;
        t.Navigation=null;
        SetRing(t);
        if(beamOwner!=t)return;
        beamOwner=null;
        double x=BeamOffset.X;
        BeamOffset.BeginAnimation(TranslateTransform.XProperty,null);
        BeamOffset.X=x;
        FadeTo(LoadStrip,0,160);
        if(!success||!SystemParameters.ClientAreaAnimation){
            FadeTo(FinishLine,0,180);
            return;
        }
        var light=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        light.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        light.KeyFrames.Add(new LinearDoubleKeyFrame(.92,KeyTime.FromTimeSpan(Ms(100))));
        light.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(Ms(280))));
        FinishLine.Opacity=0;
        FinishLine.BeginAnimation(OpacityProperty,light);
    }

    void StopLoading(Tab t){
        t.Request++;
        EndLoading(t,false);
        t.Core?.Stop();
        if(t.Core==null||string.IsNullOrEmpty(t.Core.Source)){
            t.Url="";
            Page(t,"home");
        }else{
            t.Url=t.Core.Source;
            Label(t);
            RefreshUI(true);
        }
    }
}
