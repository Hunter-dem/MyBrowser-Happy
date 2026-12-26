using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;

namespace Zatmenie;

internal static class LinkTarget {
    public static bool LocalHtml(string address){
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||!uri.IsFile||uri.IsUnc||uri.Host.Length!=0)return false;
        string path=uri.LocalPath;
        if(path.Length<4||!char.IsAsciiLetter(path[0])||path[1]!=':'||path[2]!='\\'||path.AsSpan(2).Contains(':'))return false;
        return Path.GetExtension(path).ToLowerInvariant() is ".htm" or ".html";
    }
    public static bool Valid(string address)=>address.Length<=32768&&!address.Any(char.IsControl)&&
        (Store.Web(address)||LocalHtml(address));
    public static string Parse(string[] args){
        if(args.Length==1&&Store.Web(args[0]))args=["--url",args[0]];
        if(args.Length!=2||args[1].Any(char.IsControl))return "";
        if(args[0]=="--url"&&Store.Web(args[1])){
            string address=new Uri(args[1]).AbsoluteUri;
            if(Valid(address))return address;
        }
        if(args[0]=="--html"&&Uri.TryCreate(args[1],UriKind.Absolute,out var local)&&
            LocalHtml(local.AbsoluteUri)&&Valid(local.AbsoluteUri))return local.AbsoluteUri;
        return "";
    }
}

public partial class MainWindow {
    readonly Queue<string> pendingLinks=new();
    internal void ReceiveLink(string link){
        if(quitting)return;
        if(link.Length!=0)pendingLinks.Enqueue(link);
        if(!IsLoaded)return;
        if(WindowState==WindowState.Minimized)SystemCommands.RestoreWindow(this);
        Activate();
        if(ready&&profile!=null&&pendingLinks.Count!=0)OpenWaitingLinks();
    }

    static bool AllowedLocal(Tab t,string url)=>t.LocalFile!=null&&LinkTarget.LocalHtml(url)&&
        string.Equals(new Uri(url).LocalPath,t.LocalFile,StringComparison.OrdinalIgnoreCase);

    void OpenWaitingLinks(){
        if(full)Fullscreen();
        while(pendingLinks.TryDequeue(out var target)){
            var tab=AddTab(profile,false);
            if(LinkTarget.LocalHtml(target))tab.LocalFile=new Uri(target).LocalPath;
            tab.Page="web";
            SelectTab(tab);
            Navigate(tab,target);
        }
    }
}
