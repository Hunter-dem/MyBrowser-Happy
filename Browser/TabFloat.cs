using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Zatmenie;
public partial class MainWindow {
    [DllImport("user32.dll")] static extern bool GetCursorPos(out ScreenPoint pt);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(ScreenPoint pt);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out RectI rect);
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr source,out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail,ref Thumbnail props);
    [StructLayout(LayoutKind.Sequential)] struct Thumbnail {
        public uint flags;
        public RectI dest,source;
        public byte opacity;
        public int visible,clientOnly;
    }

    // A non-activating preview stays below the pointer. The compositor mirrors
    // the visible page, so there is no image encoding or WebView creation per frame.
    sealed class TabFloat:Window {
        readonly IntPtr handle;
        IntPtr thumbnail;
        readonly double grab;
        readonly Border frame;
        static readonly Brush edge=Paint("#464858"),accent=Paint("#B5CAFF");
        public TabFloat(Tab tab,Point screen,double grip){
            grab=Math.Clamp(grip,18,237);
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            WindowStartupLocation=WindowStartupLocation.Manual;
            ShowInTaskbar=false;
            ShowActivated=false;
            Focusable=false;
            IsHitTestVisible=false;
            Topmost=true;
            Width=292;Height=168;
            Background=Paint("#101015");
            var panel=new DockPanel();
            var header=new DockPanel{Height=34,Margin=new Thickness(10,0,10,0)};
            header.Children.Add(new Image{Source=tab.Picture.Source,Width=16,Height=16,Margin=new Thickness(0,0,9,0)});
            header.Children.Add(new TextBlock{Text=tab.Text.Text,Foreground=Brushes.White,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,FontSize=13});
            DockPanel.SetDock(header,Dock.Top);
            panel.Children.Add(header);
            panel.Children.Add(new Border{Background=Paint("#08080B"),Child=new Image{
                Width=42,Height=42,Opacity=.85,Source=tab.Picture.Source}});
            frame=new Border{BorderBrush=edge,BorderThickness=new Thickness(1),Child=panel};
            Content=frame;
            handle=new WindowInteropHelper(this).EnsureHandle();
            HwndSource.FromHwnd(handle)?.AddHook(ClickThrough);
            Closed+=(_,_)=>{if(thumbnail!=IntPtr.Zero)DwmUnregisterThumbnail(thumbnail);};
            try{
                Follow(screen,false);
                Show();
                Follow(screen,false);
                if(tab==tab.Host.Active)Mirror(tab.Host);
            }catch{
                Close();
                throw;
            }
        }
        static IntPtr ClickThrough(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled){
            // Pass hit tests to the underlying strip even during a fast downward flick.
            if(message!=0x84)return IntPtr.Zero;
            handled=true;
            return new IntPtr(-1);
        }
        void Mirror(MainWindow owner){
            var hwnd=new WindowInteropHelper(owner).Handle;
            var surface=owner.Surface;
            if(surface.ActualWidth<1||surface.ActualHeight<1||!GetWindowRect(hwnd,out var rect))return;
            if(DwmRegisterThumbnail(handle,hwnd,out thumbnail)!=0)return;
            var a=surface.PointToScreen(new Point());
            var b=surface.PointToScreen(new Point(surface.ActualWidth,surface.ActualHeight));
            var scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
            double fit=Math.Min(290*scale/(b.X-a.X),132*scale/(b.Y-a.Y));
            int x=(int)((292*scale-(b.X-a.X)*fit)/2);
            int y=(int)((202*scale-(b.Y-a.Y)*fit)/2);
            var props=new Thumbnail{flags=1|2|4|8,visible=1,opacity=255,
                dest=new(){left=x,top=y,right=(int)(292*scale)-x,bottom=(int)(202*scale)-y},
                source=new(){left=(int)a.X-rect.left,top=(int)a.Y-rect.top,
                    right=(int)b.X-rect.left,bottom=(int)b.Y-rect.top}};
            DwmUpdateThumbnailProperties(thumbnail,ref props);
        }
        public void Follow(Point screen,bool docking){
            double scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
            frame.BorderBrush=docking?accent:edge;
            SetWindowPos(handle,IntPtr.Zero,(int)(screen.X-grab*scale),(int)(screen.Y+14*scale),0,0,0x15);
        }
    }

    MainWindow? DropWindow(Tab t,Point screen){
        if(windows.Count<2)return null;
        var hit=WindowFromPoint(new ScreenPoint{x=(int)screen.X,y=(int)screen.Y});
        foreach(var w in windows){
            if(!w.Accepts(t)||w.full||w.WindowState==WindowState.Minimized||
                new WindowInteropHelper(w).Handle!=hit)continue;
            var pt=w.TopStrip.PointFromScreen(screen);
            if(pt.Y>=0&&pt.Y<=w.TopStrip.ActualHeight+6&&pt.X>=0&&pt.X<w.TopStrip.ActualWidth-144)return w;
        }
        return null;
    }
    int MarkSlot(Tab t,Point screen,bool scroll){
        var group=TabGroup(t);
        var view=t.Pinned?PinnedScroll:TabScroll;
        double pointer=view.PointFromScreen(screen).X;
        if(scroll&&view.ScrollableWidth>0)EdgeScroll(view,pointer);
        double step=group.Children.Count==0?1:group.ActualWidth/group.Children.Count;
        int slot=Math.Clamp((int)Math.Round((pointer+view.HorizontalOffset)/Math.Max(1,step)),0,group.Children.Count);
        double left=view.TranslatePoint(new Point(),TopStrip).X;
        double x=left+Math.Clamp(slot*step-view.HorizontalOffset,0,view.ActualWidth);
        if(DockMark.Opacity==0){
            if(SystemParameters.ClientAreaAnimation)FadeTo(DockMark,1,100);
            else DockMark.Opacity=1;
        }
        DockX.X=Math.Round(x)-1;
        return slot;
    }
    void HideMark(){
        DockMark.BeginAnimation(OpacityProperty,null);
        DockMark.Opacity=0;
    }
}
