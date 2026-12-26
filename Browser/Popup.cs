using System;
using System.Linq;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Zatmenie;
public partial class MainWindow {
    static bool SoundCloud(string? url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&u.Scheme=="https"&&
        (u.Host=="soundcloud.com"||u.Host.EndsWith(".soundcloud.com",StringComparison.OrdinalIgnoreCase));
    static bool SoundCloudReturn(string? url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&
        u.Host=="secure.soundcloud.com"&&u.AbsolutePath.StartsWith("/web-auth-callback",StringComparison.OrdinalIgnoreCase);
    static bool SoundCloudAuth(string? url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&
        u.Host=="secure.soundcloud.com";
    static bool PendingLogin(Tab t)=>SoundCloudAuth(t.Url)||
        (t.Opener!=null&&SoundCloud(t.Opener.Url)&&!RestorableWeb(t.Url));

    // A site may close its own script-created child, never a regular or restored tab.
    void RequestPopupClose(Tab tab){
        if(quitting||tab.Dead||tab.CloseQueued)return;
        if(tab.Opener==null||tab.P.Tabs.Count<2){
            Note(tab,"ОКНО","Запрос закрыть обычную вкладку пропущен");
            return;
        }
        tab.CloseQueued=true;
        Note(tab,"ОКНО",$"Завершение окна · Родитель #{tab.Opener.Number}");
        _=Dispatcher.InvokeAsync(()=>{
            if(tab.Host.quitting||tab.Dead)return;
            tab.CloseQueued=false;
            tab.Host.CloseTab(tab,true);
        },DispatcherPriority.ContextIdle);
    }

    async void OpenPopup(Tab parent,CoreWebView2NewWindowRequestedEventArgs args){
        var deferral=args.GetDeferral();
        Tab? child=null;
        bool assigned=false;
        try{
            args.Handled=true;
            if(parent.Host.quitting||parent.Dead)return;
            if(!args.IsUserInitiated&&!string.IsNullOrEmpty(args.Uri)&&args.Uri!="about:blank"){
                Note(parent,"ОКНО","Отклонено окно без действия пользователя",args.Uri);return;
            }
            Note(parent,"ОКНО","Запрошена дочерняя вкладка",args.Uri);
            await Dispatcher.Yield(DispatcherPriority.Normal);
            if(parent.Host.quitting||parent.Dead)return;
            child=parent.Host.AddTab(parent.P,false);
            child.Opener=parent;
            child.Page="web";child.FromHome=false;child.Label="Загрузка…";
            child.Text.Text=child.Label;
            var target=await Prepare(child);
            if(target==null||parent.Dead||child.Dead||child.Host.quitting)return;
            // Keep the original opener and the same profile. Do not navigate to the
            // redirect URL again or hide the opener while the child is initializing.
            args.NewWindow=target;
            assigned=true;
            AttachFilter(child,target,target.Environment);
            Note(child,"ОКНО",$"Открыто из вкладки #{parent.Number}");
        }catch(Exception ex){
            Note(parent,"ОШИБКА","Создание окна · "+BrowserLog.Error(ex));
        }finally{
            try{deferral.Complete();}
            catch(Exception ex) when(EngineGone(ex)){
                assigned=false;
                Note(parent,"ОШИБКА","Завершение открытия · "+BrowserLog.Error(ex));
            }
            if(child!=null&&!child.Dead&&!child.Host.quitting){
                _=Dispatcher.InvokeAsync(()=>{
                    if(child.Dead||child.Host.quitting)return;
                    if(!assigned){
                        if(child.P.Tabs.Count>1)child.Host.CloseTab(child);
                        else child.Host.Page(child,"home");
                    }else if(!child.CloseQueued&&parent==child.Host.Active)child.Host.SelectTab(child);
                });
            }
        }
    }

    void HandleFailure(Tab t,CoreWebView2 source,CoreWebView2ProcessFailedEventArgs args){
        if(t.Dead||quitting||source!=t.Core)return;
        var kind=args.ProcessFailedKind;
        Note(t,"СБОЙ",$"WebView2 · {kind} · {args.Reason} · {args.ExitCode}");
        if(kind==CoreWebView2ProcessFailedKind.BrowserProcessExited){
            var env=t.P.Env;
            _=Dispatcher.InvokeAsync(()=>{
                if(windows.Count==0||env==null||env!=t.P.Env)return;
                t.P.Env=null;
                foreach(var tab in AllTabs(t.P).ToArray()){
                    if(tab.Web==null)continue;
                    tab.Request++;
                    tab.Host.EndLoading(tab,false);
                    tab.Host.ReleaseView(tab);
                    if(tab.Page!="web")continue;
                    if(PendingLogin(tab)){
                        if(tab.Opener!=null){tab.Host.RequestPopupClose(tab);continue;}
                        tab.Url="https://soundcloud.com/";
                    }
                    tab.Deferred=RestorableWeb(tab.Url)||AllowedLocal(tab,tab.Url)||tab.IsDownloads;
                    if(!tab.Deferred)tab.Page="home";
                }
                foreach(var w in windows.ToArray())if(w.Active is {} a&&a.P.Shared==t.P.Shared&&!a.CloseQueued)w.SelectTab(a);
            });
        }else if(kind==CoreWebView2ProcessFailedKind.RenderProcessExited){
            EndLoading(t,false);
            if(t.Opener!=null&&PendingLogin(t)){RequestPopupClose(t);return;}
            t.Label="Страница остановлена · F5";t.Text.Text=t.Label;
            if(Active==t)RefreshUI();
        }
    }
}
