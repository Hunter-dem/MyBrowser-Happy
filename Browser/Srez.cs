using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Zatmenie;
public partial class MainWindow {
    sealed class SiteFilter {
        internal bool Enabled=true;
        internal readonly HashSet<string> Allowed=new(StringComparer.OrdinalIgnoreCase);
        internal void Load(Store store){
            Enabled=store.Get("srez.enabled")!="0";
            foreach(var host in store.Get("srez.sites").Split('\n',StringSplitOptions.RemoveEmptyEntries))
                Allowed.Add(host);
        }
        internal bool Applies(string host)=>Enabled&&host!=""&&!Allowed.Contains(host)&&
            host is not ("accounts.google.com" or "accounts.youtube.com" or "secure.soundcloud.com" or
                         "login.live.com" or "login.microsoftonline.com" or "appleid.apple.com");
    }
    static readonly Lazy<string> script=new(()=>{
        using var js=new StreamReader(typeof(App).Assembly.GetManifestResourceStream("Srez.js")!);
        return js.ReadToEnd().Trim();
    });
    static readonly Lazy<string> playerScript=new(()=>{
        using var js=new StreamReader(typeof(App).Assembly.GetManifestResourceStream("YouTubeAds.js")!);
        return js.ReadToEnd().Trim();
    });
    static bool PlayerHost(string host)=>host is "www.youtube.com" or "youtube.com" or
        "m.youtube.com" or "music.youtube.com" or "www.youtube-nocookie.com";
    static Task UpdatePlayerRules(Tab tab,CoreWebView2 core,bool changed=false){
        return tab.PlayerUpdate=InstallPlayerRules(tab,core,tab.PlayerUpdate,changed);
    }
    static async Task InstallPlayerRules(Tab tab,CoreWebView2 core,Task previous,bool changed){
        try{
            await previous;
            if(tab.Dead||tab.Core!=core)return;
            if(tab.PlayerScript!=null){
                core.RemoveScriptToExecuteOnDocumentCreated(tab.PlayerScript);
                tab.PlayerScript=null;
            }
            var settings=tab.P.Filter;
            string key=filterKey+"Video";
            string source=playerScript.Value+"("+JsonSerializer.Serialize(key)+","+
                JsonSerializer.Serialize(settings.Allowed.Where(PlayerHost).ToArray())+")";
            if(settings.Enabled){
                string id=await core.AddScriptToExecuteOnDocumentCreatedAsync(source);
                if(tab.Dead||tab.Core!=core)return;
                tab.PlayerScript=id;
            }
            if(changed&&PlayerHost(tab.Site))
                await core.ExecuteScriptAsync(settings.Applies(tab.Site)?source:"window['"+key+"']?.off?.()");
        }catch(Exception e) when(EngineGone(e)||e is ArgumentException or NotSupportedException){
            if(!tab.Dead&&!tab.Host.quitting)Note(tab,"ОШИБКА","Срез · Плеер · "+BrowserLog.Error(e));
        }
    }
    static readonly CancellationTokenSource filterLife=new();
    static readonly string filterKey="sz"+Guid.NewGuid().ToString("N");
    static SrezRules filters=new();
    static async Task FilterLoop(){
        var stop=filterLife.Token;
        for(bool startup=true;!stop.IsCancellationRequested;startup=false){
            try{
                filters=await Task.Run(()=>SrezRules.Load(!startup,stop),stop);
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){return;}
            catch(Exception e){MostRecent?.currentLog?.Write("ОШИБКА","Срез · Списки · "+BrowserLog.Error(e));}
            try{await Task.Delay(startup?TimeSpan.FromSeconds(20):TimeSpan.FromHours(12),stop);}
            catch(OperationCanceledException){return;}
        }
    }
    static string HostOf(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&u.Scheme is "http" or "https"?u.IdnHost:"";
    static void SetFilterPage(Tab tab,string url,bool reset){
        tab.Site=HostOf(url);
        if(reset)tab.Blocks=0;
    }
    static void AttachFilter(Tab tab,CoreWebView2 core,CoreWebView2Environment env){
        core.WebResourceRequested+=(_,args)=>{
            if(tab.Host.quitting||tab.Dead||tab.Core!=core||!tab.P.Filter.Applies(tab.Site))return;
            try{
                var request=args.Request;
                if(!Uri.TryCreate(request.Uri,UriKind.Absolute,out var url)||url.Scheme is not ("https" or "http"))return;
                var type=args.ResourceContext;
                if(type==CoreWebView2WebResourceContext.Document){
                    // Address bar, links and redirects always win over the lists.
                    var headers=request.Headers;
                    if(!headers.Contains("Sec-Fetch-Dest")||headers.GetHeader("Sec-Fetch-Dest") is not ("iframe" or "frame"))return;
                }
                if(!filters.Block(url,tab.Site,type))return;
                args.Response=env.CreateWebResourceResponse(null,204,"No Content","Cache-Control: no-store\r\nContent-Length: 0");
                tab.Blocks++;
            }catch(Exception e) when(EngineGone(e)||e is ArgumentException or UriFormatException){
                if(!tab.ReportedFilterError){tab.ReportedFilterError=true;Note(tab,"ОШИБКА","Срез · Запрос · "+BrowserLog.Error(e));}
            }
        };
        try{
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.Document);
        }catch(Exception e) when(EngineGone(e)||e is NotImplementedException){
            Note(tab,"ОШИБКА","Срез · Подключение · "+BrowserLog.Error(e));
        }
        core.ContentLoading+=(_,a)=>{
            if(tab.Dead||core!=tab.Core||a.IsErrorPage)return;
            SetFilterPage(tab,core.Source,true);
            ApplyPageFilter(tab);
        };
        core.DOMContentLoaded+=(_,_)=>{
            if(!tab.Dead&&core==tab.Core)ApplyPageFilter(tab);
        };
    }
    static async void ApplyPageFilter(Tab t,bool changed=false){
        if(t.Dead||t.Core is not {} c||t.Site=="")return;
        bool enabled=t.P.Filter.Applies(t.Site);
        if(!enabled&&!changed)return;
        try{
            var payload=enabled
                ?script.Value+"("+JsonSerializer.Serialize(filterKey)+","+JsonSerializer.Serialize(t.Site)+",true)"
                :"window['"+filterKey+"']?.off?.()";
            await c.ExecuteScriptAsync(payload);
        }catch(Exception ex) when(EngineGone(ex)||ex is ArgumentException){
            if(!t.Dead&&!t.Host.quitting&&!t.ReportedFilterError){
                t.ReportedFilterError=true;Note(t,"ОШИБКА","Срез · Страница · "+BrowserLog.Error(ex));
            }
        }
    }
    void ChangeFilter(Profile p,string? exception){
        var settings=p.Filter;
        try{
            if(exception==null){
                p.Db.Set("srez.enabled",settings.Enabled?"0":"1");
                settings.Enabled=!settings.Enabled;
            }else{
                var copy=new HashSet<string>(settings.Allowed,StringComparer.OrdinalIgnoreCase);
                if(!copy.Add(exception))copy.Remove(exception);
                p.Db.Set("srez.sites",string.Join('\n',copy));
                settings.Allowed.Clear();settings.Allowed.UnionWith(copy);
            }
            foreach(var tab in AllTabs(p)){
                if(tab.Core!=null&&(exception==null||PlayerHost(exception)))
                    _=UpdatePlayerRules(tab,tab.Core,true);
                if(exception!=null&&tab.Site!=exception)continue;
                ApplyPageFilter(tab,true);
            }
            p.Log.Write("СРЕЗ",exception==null?(settings.Enabled?"Включён":"Выключен"):
                (settings.Allowed.Contains(exception)?"Исключение добавлено · ":"Исключение удалено · ")+exception);
        }catch(IOException ex){Fail(ex);}
    }

    void AddFilterMenu(ContextMenu menu,Tab t){
        var p=t.P;
        var settings=p.Filter;
        string host=t.Page=="web"?t.Site:"";
        var section=new StackPanel{MinWidth=242,Margin=new Thickness(0,3,0,3)};
        var caption=new DockPanel();
        var toggle=new Border{Width=36,Height=20,CornerRadius=new CornerRadius(10),Padding=new Thickness(3)};
        var dot=new Border{Width=14,Height=14,CornerRadius=new CornerRadius(7)};
        toggle.Child=dot;DockPanel.SetDock(toggle,Dock.Right);
        caption.Children.Add(toggle);
        caption.Children.Add(new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M 11,1 L 20,4 V 10 Q 20,16 11,21 Q 2,16 2,10 V 4 Z M 6,15 L 16,6"),
            Stroke=Paint("#C3CCEC"),StrokeThickness=1.5,VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(0,0,9,0),StrokeLineJoin=PenLineJoin.Round
        });
        caption.Children.Add(new TextBlock{Text="Срез",FontWeight=FontWeights.SemiBold,FontSize=17});
        section.Children.Add(caption);
        var status=new TextBlock{Foreground=Paint("#B5B9C9"),FontSize=12,Margin=new Thickness(0,2,0,10)};
        section.Children.Add(status);
        TextBlock Stat(string name){
            var row=new DockPanel{Margin=new Thickness(0,2,0,2)};
            var counter=new TextBlock{Text="0",FontWeight=FontWeights.SemiBold,Foreground=Paint("#D7E1FF")};
            DockPanel.SetDock(counter,Dock.Right);row.Children.Add(counter);
            row.Children.Add(new TextBlock{Text=name,FontSize=13});
            section.Children.Add(row);
            return counter;
        }
        var blocked=Stat("Запросов заблокировано");
        var hidden=Stat("Блоков скрыто");
        var cleaned=Stat("Ответов плеера очищено");
        var skipped=Stat("Нажатий «Пропустить»");
        if(!PlayerHost(host)){
            ((DockPanel)cleaned.Parent).Visibility=Visibility.Collapsed;
            ((DockPanel)skipped.Parent).Visibility=Visibility.Collapsed;
        }
        var item=new MenuItem{Header=section,StaysOpenOnClick=true,Style=(Style)FindResource(typeof(MenuItem))};
        var perSite=new MenuItem{StaysOpenOnClick=true,Style=(Style)FindResource(typeof(MenuItem))};
        var perText=new TextBlock{MaxWidth=242,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Paint("#C7D6FC")};
        perSite.Header=perText;
        var reload=new MenuItem{Header="Обновить страницу",InputGestureText="F5",Style=(Style)FindResource(typeof(MenuItem)),Visibility=Visibility.Collapsed};
        var divider=(ControlTemplate)FindResource("BrowserMenuDivider");
        var topLine=new Separator{Template=divider,Margin=new Thickness(0)};
        var endLine=new Separator{Template=divider,Margin=new Thickness(0)};
        menu.Items.Add(topLine);menu.Items.Add(item);menu.Items.Add(perSite);menu.Items.Add(reload);menu.Items.Add(endLine);
        bool showSite=host!=""&&host.Length<=253;
        bool running=false,closed=false;
        void Sync(){
            bool allowed=settings.Allowed.Contains(host);
            toggle.Background=Paint(settings.Enabled?"#CCD8FA":"#464853");
            dot.Background=Paint(settings.Enabled?"#15161B":"#FFFFFF");
            dot.HorizontalAlignment=settings.Enabled?HorizontalAlignment.Right:HorizontalAlignment.Left;
            status.Text=!settings.Enabled?"Блокировка выключена":!showSite?"Включён для этого профиля":
                allowed?"Реклама разрешена на сайте":settings.Applies(host)?"Защита от рекламы включена":"Страница входа · Без фильтрации";
            AutomationProperties.SetName(item,"Срез · "+status.Text);
            item.ToolTip=$"EasyList и RU AdList · {filters.Count:N0} правил\nСписки от {filters.Updated.ToLocalTime():dd.MM.yyyy} · Обновляются автоматически";
            perSite.Visibility=showSite&&settings.Enabled&&(allowed||settings.Applies(host))?Visibility.Visible:Visibility.Collapsed;
            perText.Text=(allowed?"Включить на ":"Разрешить рекламу на ")+host;
            perSite.ToolTip=perText.Text;
            AutomationProperties.SetName(perSite,perText.Text);
        }
        async void Stats(){
            if(closed||running)return;
            if(t.Dead||t!=Active||t.Page=="web"&&t.Site!=host){menu.IsOpen=false;return;}
            if(!showSite||t.Core==null)return;
            blocked.Text=t.Blocks.ToString("N0");
            running=true;
            try{
                var raw=await t.Core.ExecuteScriptAsync("[...(window['"+filterKey+"']?.stats?.()??[0,0]),window['"+filterKey+"Video']?.count?.()??0]");
                if(closed||raw.Length>64)return;
                var counts=JsonSerializer.Deserialize<int[]>(raw);
                if(counts is {Length:3}&&counts[0]>=0&&counts[1]>=0&&counts[2]>=0){
                    hidden.Text=counts[0].ToString("N0");skipped.Text=counts[1].ToString("N0");
                    cleaned.Text=counts[2].ToString("N0");
                }
            }catch(Exception ex) when(EngineGone(ex)||ex is JsonException){}
            finally{running=false;}
        }
        void Toggle(bool site){
            if(t!=Active||showSite&&t.Site!=host){menu.IsOpen=false;return;}
            ChangeFilter(p,site?host:null);
            if(showSite)reload.Visibility=Visibility.Visible;
            Sync();Stats();
        }
        item.Click+=(_,_)=>Toggle(false);
        perSite.Click+=(_,_)=>Toggle(true);
        reload.Click+=(_,_)=>{if(Active==t&&t.Site==host)t.Core?.Reload();};
        var clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(650)};
        clock.Tick+=(_,_)=>Stats();
        menu.Opened+=(_,_)=>{Stats();if(showSite)clock.Start();};
        menu.Closed+=(_,_)=>{closed=true;clock.Stop();};
        Sync();
    }
}
