using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Zatmenie;
public partial class MainWindow {
    // All windows and WebView2 controllers use the same STA dispatcher.
    static readonly List<MainWindow> windows=new();
    internal static MainWindow? MostRecent=>windows.FirstOrDefault(w=>!w.quitting);
    static IEnumerable<Profile> Groups(Profile p)=>windows.Where(w=>!w.quitting)
        .SelectMany(w=>w.profiles.Values).Where(g=>g.Shared==p.Shared);
    static IEnumerable<Tab> AllTabs(Profile p)=>Groups(p).SelectMany(g=>g.Tabs);

    void RegisterWindow(){
        if(MostRecent is {} main)
            foreach(var pair in main.profiles)profiles.Add(pair.Key,new(pair.Value.Shared));
        windows.Add(this);
        Activated+=(_,_)=>{
            if(quitting)return;
            windows.Remove(this);
            windows.Insert(0,this);
        };
    }
    static void AddProfile(string dir,string name){
        var shared=new ProfileData(dir,name);
        shared.Saved=ReadSession(shared.Db);
        shared.Filter.Load(shared.Db);
        foreach(var w in windows)w.profiles.Add(Path.GetFileName(dir),new(shared));
    }
    void UnregisterWindow(){
        windows.Remove(this);
        if(MostRecent is {} remaining){
            if(Application.Current.MainWindow==null||Application.Current.MainWindow==this)Application.Current.MainWindow=remaining;
            foreach(var p in profiles.Values){
                foreach(var t in AllTabs(p))if(t.Opener?.Host==this)t.Opener=null;
            }
            return;
        }
        filterLife.Cancel();
        foreach(var p in profiles.Values){
            p.Db.Dispose();
            p.Log.Finish();
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct ScreenPoint { public int x,y; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(ScreenPoint point,uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int kind,out uint dpiX,out uint dpiY);
    static void PlaceBrowser(MainWindow w,Point screen,double grab,bool resize){
        var monitor=MonitorFromPoint(new(){x=(int)screen.X,y=(int)screen.Y},2);
        var info=new MonitorInfo{size=Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfoW(monitor,ref info))return;
        var r=info.work;
        double scale=GetDpiForMonitor(monitor,0,out uint dpi,out _)==0?dpi/96.0:VisualTreeHelper.GetDpi(w).DpiScaleX;
        int width=resize?(int)Math.Min(1160*scale,(r.right-r.left)*.80):(int)(w.ActualWidth*scale);
        int height=resize?(int)Math.Min(790*scale,(r.bottom-r.top)*.80):(int)(w.ActualHeight*scale);
        width=Math.Max(width,(int)(w.MinWidth*scale));
        height=Math.Max(height,(int)(w.MinHeight*scale));
        int left=Math.Clamp((int)(screen.X-(46+grab)*scale),r.left,Math.Max(r.left,r.right-width));
        int top=Math.Clamp((int)(screen.Y-22*scale),r.top,Math.Max(r.top,r.bottom-height));
        SetWindowPos(new WindowInteropHelper(w).Handle,IntPtr.Zero,left,top,width,height,0x14);
    }

    MainWindow NewBrowser(Profile p,Point screen,double grab,SavedWindow? snapshot=null){
        var w=new MainWindow{WindowStartupLocation=WindowStartupLocation.Manual,
            WindowState=WindowState.Normal,ShowActivated=false,initial=false};
        try{
            var dest=w.profiles[Path.GetFileName(p.Folder)];
            w.RestoreOnce(dest,snapshot);
            w.AttachProfile(dest);
            new WindowInteropHelper(w).EnsureHandle();
            PlaceBrowser(w,screen,grab,true);
            w.Show();
            if(dest.Current is {} t)w.SelectTab(t);
            return w;
        }catch{
            w.Close();
            throw;
        }
    }
    void RestoreWindows(Profile p,SavedWindow[] others){
        int i=0;
        foreach(var savedWindow in others){
            double offset=36*(++i%7);
            NewBrowser(p,PointToScreen(new(170+offset,80+offset)),54,savedWindow);
        }
        Activate();
        if(Active?.Page=="web")Active.Web?.Focus();
    }
    bool Accepts(Tab t)=>!quitting&&IsVisible&&t.Host!=this&&profile?.Shared==t.P.Shared;
    MainWindow? OtherBrowser(Tab t)=>windows.FirstOrDefault(w=>w.Accepts(t));

    void Detach(Tab t,Point screen,double grab){
        if(t.Dead||t.Host!=this||t.P!=profile||quitting)return;
        if(t.P.Tabs.Count==1){
            bool resize=WindowState!=WindowState.Normal;
            WindowState=WindowState.Normal;
            PlaceBrowser(this,screen,grab,resize);
            return;
        }
        try{
            var w=NewBrowser(t.P,screen,grab);
            try{Transfer(t,w,0);}
            finally{if(w.profile?.Tabs.Count==0)w.Close();}
        }catch(Exception e){Fail(e);}
    }

    // Sample just the visible headers once on drop. Compensate for the changed
    // slot widths after layout, then settle with render transforms only.
    void AnimateInsertion(Tab moving){
        if(!SystemParameters.ClientAreaAnimation||profile is not {} p)return;
        var positions=new List<(Tab tab,double x)>();
        foreach(var tab in p.Tabs){
            if(tab==moving||!tab.Frame.IsVisible)continue;
            double x=tab.Frame.TranslatePoint(new Point(),TopStrip).X;
            if(x+tab.Frame.ActualWidth>0&&x<TopStrip.ActualWidth)positions.Add((tab,x));
        }
        if(positions.Count==0)return;
        void Arranged(object? sender,EventArgs args){
            TopStrip.LayoutUpdated-=Arranged;
            if(quitting||profile!=p||drag!=null)return;
            foreach(var (tab,x) in positions){
                if(tab.Dead||tab.Host!=this||!tab.Frame.IsVisible)continue;
                double left=tab.Frame.TranslatePoint(new Point(),TopStrip).X-Shift(tab).X;
                if(Math.Abs(x-left)>240)continue;
                Slide(tab,x-left,false);
                Slide(tab,0,true);
            }
        }
        TopStrip.LayoutUpdated+=Arranged;
    }

    void Transfer(Tab t,MainWindow dest,int slot){
        if(quitting||t.Dead||t.Host!=this||t.P!=profile||!dest.Accepts(t))return;
        FinishDrag(false);
        dest.FinishDrag(false);
        if(dest.WindowState==WindowState.Minimized)SystemCommands.RestoreWindow(dest);
        if(dest.full)dest.Fullscreen();
        var src=t.P;
        var target=dest.profile!;
        int index=src.Tabs.IndexOf(t);
        if(index<0)return;
        var sourceGroup=TabGroup(t);
        var group=dest.TabGroup(t);
        slot=Math.Clamp(slot,0,group.Children.Count);
        int position=slot+(t.Pinned?0:dest.PinnedStrip.Children.Count);
        int original=sourceGroup.Children.IndexOf(t.Frame);
        if(original<0)return;

        AnimateInsertion(t);
        dest.AnimateInsertion(t);
        // Reparent the existing HwndHost while both HWNDs are alive. Never dispose
        // or navigate on transfer. Keep both tab lists intact until reparent succeeds.
        try{
            if(t.Web is {} view){
                Surface.Children.Remove(view);
                dest.Surface.Children.Add(view);
            }
            sourceGroup.Children.RemoveAt(original);
            group.Children.Insert(slot,t.Frame);
        }catch(Exception e){
            if(t.Frame.Parent==group)group.Children.Remove(t.Frame);
            if(t.Frame.Parent==null)sourceGroup.Children.Insert(original,t.Frame);
            if(t.Web is {} view){
                if(view.Parent==dest.Surface)dest.Surface.Children.Remove(view);
                if(view.Parent==null)Surface.Children.Add(view);
            }
            Fail(e);
            return;
        }
        if(beamOwner==t)ClearBeam();
        src.Tabs.RemoveAt(index);
        t.Host=dest;
        t.P=target;
        target.Tabs.Insert(position,t);
        bool selected=src.Current==t;
        if(selected)src.Current=null;
        if(src.Tabs.Count==0){
            src.Opened=false;
            pendingSaves.Remove(src);
        }else Remember(src);
        dest.Remember(target);
        Fit();
        dest.Fit();
        if(selected&&src.Tabs.Count>0)SelectTab(src.Tabs[Math.Min(index,src.Tabs.Count-1)]);
        dest.Activate();
        dest.SelectTab(t);
        dest.RevealAfterMove(t);
        if(SystemParameters.ClientAreaAnimation){
            t.Frame.Opacity=.5;
            FadeTo(t.Frame,1,115);
        }
        Note(t,"ВКЛАДКА","Перенесена в другое окно");
        if(src.Tabs.Count==0){
            if(profiles.Values.Any(p=>p.Tabs.Count>0))Choose();
            else Close();
        }
    }
}
