using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace Zatmenie;
public partial class MainWindow {
    const string Accounts="https://accounts.google.com/";
    long lastPanel=-10000;
    // Only the explicit Chrome menu command calls this. Keep sign-in state in the original tab.
    static string LoginPage(string site){
        if(!Uri.TryCreate(site,UriKind.Absolute,out var u)||u.Scheme!="https"||!u.IsDefaultPort||
           u.UserInfo.Length!=0||u.IsLoopback||u.HostNameType!=UriHostNameType.Dns)return Accounts;
        if(u.Host is "accounts.google.com" or "html.duckduckgo.com" or "duckduckgo.com")return Accounts;
        var path=u.AbsolutePath;
        if(!Regex.IsMatch(path,@"^/(?:[A-Za-z]{2}(?:-[A-Za-z]{2})?/)?(?:(?:auth/|account/|accounts/)?(?:login|signin|sign-in|log-in|sign_in)/?)?$",
             RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))path="/";
        return u.GetLeftPart(UriPartial.Authority)+path;
    }
    string ChromeProfile(Tab t){
        string id=Path.GetFileName(t.P.Folder);
        return Regex.IsMatch(id,@"^(Default|Profile \d+)$")?id:"";
    }
    void OpenChrome(Tab t,string site){
        if(t!=Active||quitting||Environment.TickCount64-lastPanel<1500)return;
        lastPanel=Environment.TickCount64;
        var dest=LoginPage(site);
        var id=ChromeProfile(t);
        var bounds=SystemParameters.WorkArea;
        var scale=System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var monitor=MonitorFromWindow(new WindowInteropHelper(this).Handle,2);
        var info=new MonitorInfo{size=Marshal.SizeOf<MonitorInfo>()};
        if(GetMonitorInfoW(monitor,ref info)){
            var r=info.work; bounds=new Rect(r.left,r.top,r.right-r.left,r.bottom-r.top);
        }else bounds.Scale(scale.DpiScaleX,scale.DpiScaleY);
        _=ShowPanel(dest,id,bounds,scale.DpiScaleX);
    }
    async Task ShowPanel(string dest,string id,Rect bounds,double dpi){
        try{
            const string app=@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe";
            var exe=(Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+app,"",null) as string ??
                     Registry.GetValue(@"HKEY_CURRENT_USER\"+app,"",null) as string ??
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Google","Chrome","Application","chrome.exe")).Trim('"');
            if(!File.Exists(exe))throw new FileNotFoundException("Не найден Google Chrome");
            var launch=new ProcessStartInfo(exe){UseShellExecute=false};
            launch.ArgumentList.Add("--new-window");
            launch.ArgumentList.Add("--window-size=620,780");
            if(id!="")launch.ArgumentList.Add("--profile-directory="+id);
            else launch.ArgumentList.Add("--incognito");
            launch.ArgumentList.Add(dest);
            var prior=Windows(exe);
            using var process=Process.Start(launch);
            if(process==null)throw new IOException("Не удалось открыть Chrome");
            for(int i=0;i<36&&!quitting;i++){
                await Task.Delay(130);
                var front=GetForegroundWindow();
                if(prior.Contains(front)||!IsWindowVisible(front)||!ChromeWindow(front,exe))continue;
                int width=(int)Math.Min(620*dpi,bounds.Width);
                int height=(int)Math.Min(780*dpi,bounds.Height);
                if(IsZoomed(front))ShowWindowAsync(front,9);
                await Task.Delay(100);
                if(GetForegroundWindow()!=front||!ChromeWindow(front,exe))return;
                SetWindowPos(front,IntPtr.Zero,(int)(bounds.X+(bounds.Width-width)/2),
                    (int)(bounds.Y+(bounds.Height-height)/2),width,height,0x0014);
                return;
            }
        }catch(Exception ex){if(!quitting)_=Dispatcher.InvokeAsync(()=>Fail(ex));}
    }
    static bool ChromeWindow(IntPtr hwnd,string exe){
        var cls=new StringBuilder(128);
        GetClassNameW(hwnd,cls,cls.Capacity);
        if(cls.ToString()!="Chrome_WidgetWin_1")return false;
        try{
            GetWindowThreadProcessId(hwnd,out int pid);
            using var p=Process.GetProcessById(pid);
            return string.Equals(p.MainModule?.FileName,exe,StringComparison.OrdinalIgnoreCase);
        }catch(Exception){return false;}
    }
    static HashSet<IntPtr> Windows(string exe){
        var all=new HashSet<IntPtr>();
        EnumWindows((hwnd,_)=>{if(ChromeWindow(hwnd,exe))all.Add(hwnd);return true;},IntPtr.Zero);
        return all;
    }
    [StructLayout(LayoutKind.Sequential)]struct RectI{public int left,top,right,bottom;}
    [StructLayout(LayoutKind.Sequential)]struct MonitorInfo{public int size;public RectI screen,work;public int flags;}
    delegate bool EachWindow(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumWindows(EachWindow cb,IntPtr data);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr hwnd,int cmd);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr hwnd,int flags);
    [DllImport("user32.dll")]static extern bool GetMonitorInfoW(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassNameW(IntPtr hwnd,StringBuilder cls,int length);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,int flags);
}
