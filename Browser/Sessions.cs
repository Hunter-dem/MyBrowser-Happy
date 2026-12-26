using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace Zatmenie;

public partial class MainWindow {
    // One atomic SQLite value per profile. No WebView storage or form data is copied.
    const string SessionKey="open-tabs.v1";
    sealed record SavedTab(string Page,string Url,string Title,bool Pinned=false);
    sealed record SavedWindow(int Selected,SavedTab[] Tabs,SavedWindow[]? Others=null);
    static bool exiting;
    void ExitAll(){
        SaveBeforeExit();
        Application.Current.Shutdown();
    }
    static void SaveBeforeExit(){
        if(exiting)return;
        foreach(var window in windows.ToArray())window.FlushSessions(true);
        exiting=true;
    }
    readonly HashSet<Profile> pendingSaves=new();
    readonly DispatcherTimer saveTimer=new(){Interval=TimeSpan.FromMilliseconds(750)};

    void StartSessions(){
        saveTimer.Tick+=(_,_)=>FlushSessions();
        Application.Current.SessionEnding+=SessionEnding;
    }
    void SessionEnding(object sender,SessionEndingCancelEventArgs e)=>SaveBeforeExit();
    void FinishSessions(){
        Application.Current.SessionEnding-=SessionEnding;
        FlushSessions(true);
    }
    static SavedWindow? ReadSession(Store db){
        var json=db.Get(SessionKey);
        if(string.IsNullOrEmpty(json))return null;
        try{
            var snapshot=JsonSerializer.Deserialize<SavedWindow>(json);
            if(snapshot?.Tabs==null||snapshot.Tabs.Any(t=>t==null||t.Url==null||t.Title==null))return null;
            var others=snapshot.Others?.Where(w=>w?.Tabs is {Length:>0}&&
                w.Tabs.All(t=>t?.Url!=null&&t.Title!=null)).Select(w=>DropExpiredLogin(w with {Others=null})).ToArray();
            return DropExpiredLogin(snapshot) with {Others=others};
        }catch(JsonException){return null;}
    }
    static bool RestorableWeb(string url){
        if(!Store.Web(url))return false;
        var uri=new Uri(url);
        if(uri.Host is "accounts.google.com" or "accounts.youtube.com" or "secure.soundcloud.com")return false;
        if(uri.Host=="youtube.com"||uri.Host.EndsWith(".youtube.com",StringComparison.OrdinalIgnoreCase)){
            var path=uri.AbsolutePath.TrimEnd('/');
            if(path.Equals("/signin",StringComparison.OrdinalIgnoreCase)||
               path.Equals("/signin_passive",StringComparison.OrdinalIgnoreCase))return false;
        }
        return true;
    }
    // Login callbacks are single-use messages for the originating page. A new
    // standalone tab after restart has no opener and cannot finish that exchange.
    static SavedWindow DropExpiredLogin(SavedWindow snapshot){
        if(!snapshot.Tabs.Any(t=>SoundCloudAuth(t.Url)))return snapshot;
        int selected=Math.Clamp(snapshot.Selected,0,snapshot.Tabs.Length-1);
        var tabs=snapshot.Tabs.Where(t=>!SoundCloudAuth(t.Url)).ToList();
        int sc=tabs.FindLastIndex(t=>SoundCloud(t.Url));
        if(sc<0){
            sc=tabs.Count;
            tabs.Add(new("web","https://soundcloud.com/","SoundCloud"));
        }
        int target=SoundCloudAuth(snapshot.Tabs[selected].Url)?sc:
            snapshot.Tabs.Take(selected).Count(t=>!SoundCloudAuth(t.Url));
        return new(target,tabs.ToArray());
    }

    static SavedWindow CaptureWindow(Profile p){
        var selected=p.Current;
        var tabs=p.Tabs.Where(t=>!PendingLogin(t)).ToList();
        int index=selected==null?-1:tabs.IndexOf(selected);
        var entries=tabs.Select(t=>Capture(t) with {Pinned=t.Pinned}).ToList();
        if(index<0&&tabs.Count!=p.Tabs.Count){
            index=selected?.Opener==null?-1:tabs.IndexOf(selected.Opener);
            if(index<0)index=tabs.FindLastIndex(t=>SoundCloud(t.Url));
            if(index<0){
                index=entries.Count;
                entries.Add(new("web","https://soundcloud.com/","SoundCloud"));
            }
        }
        return new(Math.Max(0,index),entries.ToArray());
    }
    static SavedTab Capture(Tab t){
        if(t.Page=="web"){
            if(t.IsDownloads&&t.Url=="about:blank")return new("downloads","","Загрузки");
            if(RestorableWeb(t.Url)||AllowedLocal(t,t.Url)){
                var title=string.IsNullOrWhiteSpace(t.Label)||t.Label=="Загрузка…" ? t.Url : t.Label;
                return new("web",t.Url,title);
            }
        }
        return t.Page switch{
            "history"=>new("history","","История"),
            "stars"=>new("stars","","Закладки"),
            _=>new("home","","Новая вкладка")
        };
    }

    // Only the chosen profile builds tab controls. Hidden web tabs have no renderer
    // until selected, so restoration cannot start background audio or reload every site.
    void RestoreOnce(Profile p,SavedWindow? snapshot){
        if(p.Opened)return;
        if(snapshot!=null&&snapshot.Tabs.Length>0){
            foreach(var saved in snapshot.Tabs){
                var tab=AddTab(p,false);
                switch(saved.Page){
                    case "web" when RestorableWeb(saved.Url)||LinkTarget.LocalHtml(saved.Url):
                        tab.Page="web";
                        tab.Url=saved.Url;
                        if(LinkTarget.LocalHtml(tab.Url))tab.LocalFile=new Uri(tab.Url).LocalPath;
                        tab.Label=string.IsNullOrWhiteSpace(saved.Title)?tab.Url:saved.Title;
                        tab.Deferred=true;
                        break;
                    case "downloads":
                        tab.IsDownloads=true;tab.Page="web";tab.Url="about:blank";
                        tab.Label="Загрузки";tab.Deferred=true;
                        break;
                    case "history":tab.Page="history";tab.Label="История";break;
                    case "stars":tab.Page="stars";tab.Label="Закладки";break;
                }
                tab.Text.Text=tab.Label;
                tab.Frame.ToolTip=tab.Label;
                if(saved.Pinned)StylePin(tab,true);
            }
            p.Current=p.Tabs[Math.Clamp(snapshot.Selected,0,p.Tabs.Count-1)];
            p.Tabs=p.Tabs.OrderByDescending(t=>t.Pinned).ToList();
        }
        p.Opened=true;
    }
    void ResumeIfNeeded(Tab t){
        if(!t.Deferred||t.Page!="web"||t.Dead)return;
        t.Deferred=false;
        if(t.IsDownloads)OpenDownloadsOnTab(t);
        else Navigate(t,t.Url,restoring:true);
    }

    void Remember(Profile p){
        if(quitting||!p.Opened)return;
        pendingSaves.Add(p);
        if(!saveTimer.IsEnabled)saveTimer.Start();
    }
    void FlushSessions(bool closing=false){
        saveTimer.Stop();
        if(exiting)return;
        if(closing){
            foreach(var p in profiles.Values)if(p.Opened)pendingSaves.Add(p);
        }
        foreach(var p in pendingSaves.ToArray()){
            try{
                // The window being closed has already set quitting. A normal X closes
                // just that window. ExitAll snapshots every group before any close.
                var groups=Groups(p).Where(g=>g.Opened&&g.Tabs.Count!=0).ToArray();
                var snapshot=CaptureWindow(groups.FirstOrDefault()??p);
                if(groups.Length>1)snapshot=snapshot with {Others=groups.Skip(1).Select(CaptureWindow).ToArray()};
                if(groups.Length==0)p.Shared.Saved=snapshot;
                p.Db.Set(SessionKey,JsonSerializer.Serialize(snapshot));
                if(closing)p.Log.Write("СЕАНС",$"Сохранено вкладок · {snapshot.Tabs.Length}");
                pendingSaves.Remove(p);
            }catch(IOException ex){
                p.Log.Write("ОШИБКА","Сохранение сессии · "+BrowserLog.Error(ex));
                if(closing&&!p.Warned){
                    p.Warned=true;
                    MessageBox.Show("Не удалось сохранить вкладки профиля «"+p.Name+"»\n"+ex.Message,
                        "Затмение",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            }
        }
    }
}
