using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Controls.Primitives;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using static Store;

namespace Zatmenie;
public partial class MainWindow:Window {
    // Profiles share engine and persistent data. Tab order and selection belong to a window.
    sealed class ProfileData(string folder,string name) {
        public readonly string Folder=folder,Name=name;
        public readonly Store Db=new(folder);
        public readonly BrowserLog Log=new(folder);
        public readonly SiteFilter Filter=new();
        public readonly Stack<string> Closed=new();
        public int NextNumber;
        public Task<CoreWebView2Environment>? Env;
        public SavedWindow? Saved;
    }
    sealed class Profile(ProfileData data) {
        public readonly ProfileData Shared=data;
        public string Folder=>Shared.Folder;
        public string Name=>Shared.Name;
        public Store Db=>Shared.Db;
        public BrowserLog Log=>Shared.Log;
        public SiteFilter Filter=>Shared.Filter;
        public Stack<string> Closed=>Shared.Closed;
        public Task<CoreWebView2Environment>? Env {get=>Shared.Env;set=>Shared.Env=value;}
        public List<Tab> Tabs=new();
        public Tab? Current;
        public bool Opened,Warned;
        public int TabCount=>Opened?Tabs.Count:Shared.Saved?.Tabs.Length??0;
    }
    sealed class Tab(Profile p,MainWindow host){
        public MainWindow Host=host;
        public Profile P=p;
        public readonly int Number=++p.Shared.NextNumber;
        public Tab? Opener;
        public bool CloseQueued;
        public long StartedAt;
        public string Site="";
        public int Blocks;
        public bool ReportedFilterError;
        public string? PlayerScript;
        public Task PlayerUpdate=Task.CompletedTask;
        public WebView2? Web;
        public CoreWebView2? Core;
        public string Page="home",Label="Новая вкладка",Url="";
        public bool Busy,Dead,FromHome=true;
        public bool Deferred,IsDownloads;
        public ulong? Navigation;
        public long Request;
        public Grid Ring=null!;
        public string? LocalFile;
        public Border Frame=new();
        public bool Pinned;
        public Button CloseButton=null!;
        public Grid TabMark=null!;
        public Image Picture=new(){Width=16,Height=16};
        public TextBlock Text=new(){VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        public long Visit;
    }
    static SolidColorBrush Paint(string hex)=>(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    readonly Dictionary<string,Profile> profiles=new();
    Profile? profile;
    Tab? Active=>profile?.Current;
    readonly WebView2 shell=NewView();
    bool ready,quitting,full,initial=true;
    WindowState saved;
    static WebView2 NewView()=>new(){DefaultBackgroundColor=System.Drawing.Color.FromArgb(5,5,7),Visibility=Visibility.Collapsed};
    public MainWindow(){
        InitializeComponent();
        RegisterWindow();
        EnableTabDragging();
        AppDomain.CurrentDomain.UnhandledException+=OnFatal;
        Application.Current.DispatcherUnhandledException+=OnDispatcherFailure;
        StartSessions();
        SystemParameters.StaticPropertyChanged+=MotionChanged;
        Deactivated+=(_,_)=>Suggestions.IsOpen=false;
        LocationChanged+=(_,_)=>Suggestions.IsOpen=false;
        SizeChanged+=(_,_)=>Fit();
        Closed+=(_,_)=>{
            quitting=true;
            typing.Stop();
            FinishSessions();
            SystemParameters.StaticPropertyChanged-=MotionChanged;
            ClearBeam();
            foreach(var p in profiles.Values){
                foreach(var t in p.Tabs){t.Dead=true;ReleaseView(t);}
                p.Current=null;
                p.Tabs.Clear();
            }
            shell.Dispose();
            UnregisterWindow();
            AppDomain.CurrentDomain.UnhandledException-=OnFatal;
            Application.Current.DispatcherUnhandledException-=OnDispatcherFailure;
        };
    }
    protected override void OnSourceInitialized(EventArgs e){
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(FilterMenuActivation);
    }

    static IntPtr FilterMenuActivation(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){
        const int WM_SYSCOMMAND=0x0112, SC_KEYMENU=0xF100;
        // Alt release after a layout change can enter the native menu loop even
        // without a menu bar. Keep explicit menu keys (e.g. Alt+Space) intact.
        if(message==WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0)==SC_KEYMENU && lParam==IntPtr.Zero)
            handled=true;
        return IntPtr.Zero;
    }

    void Fail(Exception ex){
        currentLog?.Write("ОШИБКА",BrowserLog.Error(ex));
        if(!quitting)MessageBox.Show(this,ex.Message,"Затмение",MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    async void Launch(object sender,RoutedEventArgs e){
        try{
            WindowChanged(this,EventArgs.Empty);
            if(profiles.Count==0){
                _=FilterLoop();
                Directory.CreateDirectory(Root);
                foreach(string dir in Directory.GetDirectories(Root).Order()){
                    string f=Path.Combine(dir,"name.txt");
                    if(File.Exists(f))AddProfile(dir,File.ReadAllText(f));
                }
                if(profiles.Count==0)Create("Основной");
            }
            Surface.Children.Add(shell);
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Root,"Interface"));
            if(quitting)return;
            await shell.EnsureCoreWebView2Async(env);
            if(quitting)return;
            var ui=shell.CoreWebView2;
            ui.Settings.AreDevToolsEnabled=false;
            ui.Settings.AreDefaultContextMenusEnabled=false;
            ui.Settings.IsZoomControlEnabled=false;
            ui.Settings.AreBrowserAcceleratorKeysEnabled=false;
            ui.Settings.IsStatusBarEnabled=false;
            ui.Settings.AreHostObjectsAllowed=false;
            ui.Settings.IsPasswordAutosaveEnabled=false;
            ui.NewWindowRequested+=(_,a)=>a.Handled=true;
            ui.NavigationStarting+=(_,a)=>{if(ready)a.Cancel=true;};
            ui.WebMessageReceived+=Message;
            ui.NavigationCompleted+=(_,a)=>{
                if(!a.IsSuccess||ready)return;
                if(quitting)return;
                ready=true;
                if(profile==null)Choose();
                else if(pendingLinks.Count>0)OpenWaitingLinks();
                else if(Active is {Page:not "web"} local){Local(local);if(IsActive)shell.Focus();}
            };
            using var reader=new StreamReader(typeof(App).Assembly.GetManifestResourceStream("Home.html")!);
            if(Active?.Page!="web")shell.Visibility=Visibility.Visible;
            ui.NavigateToString(reader.ReadToEnd());
        }catch(Exception ex){Fail(ex);}
    }
    void Create(string name){
        var id=Guid.NewGuid().ToString("N");var dir=Path.Combine(Root,id);
        Directory.CreateDirectory(dir);File.WriteAllText(Path.Combine(dir,"name.txt"),name);
        AddProfile(dir,name);
    }
    void Send(object o){if(ready&&!quitting)shell.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(o));}
    void Choose(){
        if(!ready)return;
        FinishDrag(false);
        journal?.Close();
        currentLog?.Write("ПРОФИЛЬ","Переход к выбору профиля");
        currentLog=null;
        FlushSessions();
        if(full)Fullscreen();
        if(Active?.Web is {} v)v.Visibility=Visibility.Collapsed;
        profile=null;
        HideAddresses();
        ClearBeam();
        PinnedStrip.Children.Clear();Strip.Children.Clear();Tools.Visibility=TabTools.Visibility=Visibility.Collapsed;
        Title="Затмение";shell.Visibility=Visibility.Visible;
        Send(new{page="choose",intro=initial,people=profiles.Select(x=>new{id=x.Key,name=x.Value.Name,count=x.Value.TabCount})});
        initial=false;shell.Focus();
    }
    void OpenProfile(Profile p){
        currentLog=p.Log;
        var saved=p.Opened?null:p.Shared.Saved;
        p.Log.Start();
        if(saved!=null)
            p.Log.Write("СЕАНС",$"Восстановление · Вкладок {saved.Tabs.Length}");
        p.Log.Write("ПРОФИЛЬ",$"Выбран профиль · Вкладок {p.TabCount}");
        p.Shared.Saved=null;
        RestoreOnce(p,saved);
        AttachProfile(p);
        if(pendingLinks.Count>0)OpenWaitingLinks();
        else if(p.Current!=null)SelectTab(p.Current);
        else AddTab();
        if(saved?.Others is {Length:>0} others)RestoreWindows(p,others);
    }
    void AttachProfile(Profile p){
        currentLog=p.Log;
        profile=p;TabTools.Visibility=Tools.Visibility=Visibility.Visible;
        Person.Content=p.Name.Trim().Substring(0,1).ToUpperInvariant();
        Person.ToolTip=p.Name+" · Сменить профиль";
        GoogleButton.ToolTip="Аккаунт Google в «Затмении» · "+p.Name;
        PinnedStrip.Children.Clear();Strip.Children.Clear();
        foreach(var t in p.Tabs)TabGroup(t).Children.Add(t.Frame);
        Fit();
    }
    async void Message(object? sender,CoreWebView2WebMessageReceivedEventArgs e){
        if(!ready||quitting||shell.Visibility!=Visibility.Visible)return;
        try{
            using var doc=JsonDocument.Parse(e.WebMessageAsJson);var o=doc.RootElement;
            string Arg(string key)=>o.TryGetProperty(key,out var prop)?prop.ToString().Trim():"";
            var cmd=Arg("cmd");var val=Arg("value");
            if(profile==null){
                if(cmd=="select"&&profiles.TryGetValue(val,out var p))OpenProfile(p);
                if(cmd=="create"&&val.Length is >0 and <=32){Create(val);Choose();}
                return;
            }
            if(Active is not {} t || t.Page=="web")return;
            var db=profile.Db;
            switch(cmd){
                case "open":if(val.Length>0)Navigate(t,Input(val));break;
                case "page":if(val is "home" or "history" or "stars")Page(t,val);break;
                case "profile":Choose();break;
                case "find":if(t.Page is "history" or "stars")Rows(t,val,Arg("offset"));break;
                case "pin":
                    var address=Input(val);
                    if(Web(address)&&val.Length>0&&db.Scalar("SELECT COUNT(*) FROM pins")!="8"){
                        var label=Arg("title");
                        db.Run($"INSERT OR REPLACE INTO pins(url,title) VALUES({Q(address)},{Q(label.Length>0?label:new Uri(address).Host)})");
                    }
                    Local(t);break;
                case "remove":
                    if(long.TryParse(val,out var id)){
                        string table=t.Page=="history"?"visits":t.Page=="stars"?"stars":"pins";
                        db.Run($"DELETE FROM {table} WHERE id={id}");
                        if(t.Page=="home")Local(t);else Rows(t,Arg("filter"),"0");
                    }
                    break;
                case "clear":
                    if(t.Page=="history"){
                        var engine=await Prepare(t);
                        if(engine==null||t.Dead)return;
                        await engine.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.BrowsingHistory);
                        if(t.Dead)return;
                        db.Run("DELETE FROM visits;");
                        foreach(var w in AllTabs(t.P))w.Visit=0;
                        if(t.Host.Active==t&&t.Page=="history")t.Host.Rows(t,"","0");
                    }break;
            }
        }catch(Exception ex){Fail(ex);}
    }
    void Rows(Tab t,string term,string skip){
        int offset=int.TryParse(skip,out var x)&&x>0?x:0;
        var history=t.Page=="history";var db=t.P.Db;
        var cols=history?"id,url,title,stamp":"id,url,title,0";
        var table=history?"visits":"stars";var order=history?"stamp DESC,id DESC":"id DESC";
        var text=term.ToLowerInvariant();
        string filter=text.Length==0?"":$" WHERE instr(lower(url),{Q(text)}) OR instr(lower(title),{Q(text)}) OR instr(title,{Q(term)}) OR instr(title,{Q(term.ToUpperInvariant())})";
        var rows=db.Run($"SELECT {cols} FROM {table}{filter} ORDER BY {order} LIMIT 101 OFFSET {offset}",true);
        Send(new{page="results",kind=t.Page,rows=rows.Take(100),more=rows.Count>100,offset,term});
    }
    void Local(Tab t){
        if(t!=Active)return;
        var db=t.P.Db;
        if(t.Page=="home"&&db.Get("seed")==""){
            db.Run("BEGIN; INSERT OR IGNORE INTO pins(url,title) VALUES ('https://www.youtube.com/','YouTube'),('https://mail.google.com/','Почта'),('https://web.telegram.org/','Telegram'); COMMIT;");
            db.Set("seed","done");
        }
        Send(new{page=t.Page,pins=db.Run("SELECT id,url,title FROM pins ORDER BY id",true)});
        if(t.Page!="home")Rows(t,"","0");
    }
    static string Input(string value){
        value=value.Trim();
        if(Web(value))return value;
        if(!value.Any(char.IsWhiteSpace)&&Uri.TryCreate("https://"+value,UriKind.Absolute,out var uri)
            &&(uri.Host.Contains('.')||uri.IsLoopback||uri.HostNameType==UriHostNameType.IPv6)&&uri.UserInfo=="")
            return uri.AbsoluteUri;
        return "https://html.duckduckgo.com/html/?q="+Uri.EscapeDataString(value);
    }
    void Fit(){
        if(profile==null||TabScroll==null||PinnedScroll==null)return;
        double budget=Math.Max(160,ActualWidth-304);
        int pins=PinnedStrip.Children.Count,regular=Strip.Children.Count;
        PinnedScroll.MaxWidth=regular==0?budget:Math.Floor(budget*.44);
        TabScroll.MaxWidth=budget-Math.Min(pins*(PinnedWidth+3),PinnedScroll.MaxWidth);
        var width=Math.Clamp(Math.Floor(TabScroll.MaxWidth/Math.Max(1,regular))-4,108,226);
        foreach(var t in profile.Tabs){
            double desired=t.Pinned?PinnedWidth:width;
            if(t.Frame.Width!=desired)t.Frame.Width=desired;
        }
    }
    void ScrollTabs(object sender,MouseWheelEventArgs e){
        var scroller=(ScrollViewer)sender;
        scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset-e.Delta);e.Handled=true;
    }
    Tab AddTab(Profile? owner=null,bool select=true){
        var p=owner??profile!;
        if(profile==p)FinishDrag(false);
        var t=new Tab(p,this);p.Tabs.Add(t);
        var b=t.Frame;b.Height=34;b.CornerRadius=new CornerRadius(10,10,0,0);b.Padding=new Thickness(12,0,4,0);b.Margin=new Thickness(1,0,2,0);
        b.Background=Paint("#101014");t.Picture.Source=Icon;
        var panel=new DockPanel();b.Child=panel;
        var close=t.CloseButton=new Button{Content="\uE8BB",FontSize=10.5,Width=25,Height=25,ToolTip="Закрыть вкладку"};
        close.Click+=(_,_)=>t.Host.CloseTab(t);
        t.TabMark=TabIcon(t);
        DockPanel.SetDock(close,Dock.Right);panel.Children.Add(close);panel.Children.Add(t.TabMark);panel.Children.Add(t.Text);
        t.Text.Text=t.Label;
        b.RenderTransform=new TranslateTransform();
        b.MouseLeftButtonDown+=(_,a)=>{
            if(a.Handled||close.IsMouseOver)return;
            a.Handled=true;
            t.Host.StartDrag(t,a);
        };
        b.MouseDown+=(_,a)=>{if(a.ChangedButton==MouseButton.Middle){t.Host.CloseTab(t);a.Handled=true;}};
        b.PreviewMouseRightButtonUp+=(_,a)=>{a.Handled=true;t.Host.TabMenu(t);};
        b.MouseEnter+=(_,_)=>{if(t.Host.Active!=t&&t.Host.drag==null)b.Background=TabHover;};
        b.MouseLeave+=(_,_)=>{if(t.Host.Active!=t&&t.Host.drag?.Tab!=t)b.Background=TabIdle;};
        if(profile==p){Strip.Children.Add(b);Fit();if(select)SelectTab(t);}
        if(p.Opened)Note(t,"ВКЛАДКА","Новая вкладка");
        Remember(p);
        return t;
    }
    void CloseTab(Tab t,bool requestedBySite=false){
        if(t.Dead)return;
        var p=t.P;int index=p.Tabs.IndexOf(t);
        if(index<0)return;
        var opener=t.Opener;
        if(requestedBySite&&(opener==null||p.Tabs.Count<2))return;
        if(profile==p)FinishDrag(false);
        Note(t,"ВКЛАДКА",requestedBySite?"Всплывающее окно закрылось":"Закрыта пользователем");
        if(!requestedBySite&&RestorableWeb(t.Url))p.Closed.Push(t.Url);
        t.Dead=true;p.Tabs.Remove(t);TabGroup(t).Children.Remove(t.Frame);
        foreach(var child in AllTabs(p))if(child.Opener==t)child.Opener=null;
        t.Opener=null;
        Remember(p);
        SetRing(t);
        if(beamOwner==t)ClearBeam();
        ReleaseView(t);
        if(p.Current==t){
            p.Current=null;
            if(p.Tabs.Count==0){
                if(p==profile){if(profiles.Values.Any(f=>f.Tabs.Count>0))Choose();else Close();}
                return;
            }
            var next=opener is {Dead:false}&&p.Tabs.Contains(opener)?opener:p.Tabs[Math.Min(index,p.Tabs.Count-1)];
            if(p==profile)SelectTab(next);else p.Current=next;
        }
        Fit();
    }
    void SelectTab(Tab t){
        if(t.P!=profile||t.Dead)return;
        if(Active!=t)FinishDrag(false);
        if(Active!=t)Note(t,"ВКЛАДКА","Выбрана");
        Suggestions.IsOpen=false;
        if(Active is {} old&&old!=t){
            old.Frame.Background=Paint("#101014");
            if(old.Web is {} previous)previous.Visibility=Visibility.Collapsed;
        }
        profile.Current=t;t.Frame.Background=Paint("#212127");
        SetRing(t);SyncBeam();
        t.Frame.BringIntoView();
        if(t.Page=="web"){
            shell.Visibility=Visibility.Collapsed;
            if(t.Web!=null){t.Web.Visibility=Visibility.Visible;t.Web.Focus();}
        }else{
            if(t.Web!=null)t.Web.Visibility=Visibility.Collapsed;
            shell.Visibility=Visibility.Visible;if(ready){shell.Focus();Local(t);}
        }
        RefreshUI(true);
        Remember(t.P);
        ResumeIfNeeded(t);
    }
    void Page(Tab t,string page){
        t.Page=page;
        Remember(t.P);
        if(t==Active)SelectTab(t);
    }
    void RefreshUI(bool force=false){
        if(Active is not {} t)return;
        UpdateAddresses(t);
        var web=t.Page=="web";
        var title=t.Page switch{"home"=>"Новая вкладка","history"=>"История","stars"=>"Закладки",_=>t.Label};
        t.Text.Text=title;t.Frame.ToolTip=title;
        if(!web)t.Picture.Source=Icon;
        var url=web?t.Url:"";
        if(force||!Address.IsKeyboardFocused)Address.Text=url;
        Hint.Visibility=Address.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Symbol.Text=!web?"\uE721":url.StartsWith("https://")?"\uE72E":"\uE7BA";
        Symbol.ToolTip=!web?"Поиск":url.StartsWith("https://")?"HTTPS":"Проверяй адрес сайта";
        StarButton.IsEnabled=web&&Web(url);
        StarButton.Content=StarButton.IsEnabled&&t.P.Db.Scalar($"SELECT id FROM stars WHERE url={Q(url)}")!=""?"\uE735":"\uE734";
        BackButton.IsEnabled=web?(t.Core?.CanGoBack==true||t.FromHome):t.Page!="home";
        ForwardButton.IsEnabled=web?t.Core?.CanGoForward==true:t.Core!=null;
        RefreshButton.Content=web&&t.Busy?"\uE711":"\uE72C";
        RefreshButton.ToolTip=web&&t.Busy?"Остановить":"Обновить  F5";
    }
    int suggestion=-1;
    readonly System.Windows.Threading.DispatcherTimer typing=new(){Interval=TimeSpan.FromMilliseconds(160)};
    void AddressChanged(object sender,TextChangedEventArgs e){
        if(Hint!=null)Hint.Visibility=Address.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(Suggestions==null)return;
        typing.Stop();suggestion=-1;Suggestions.IsOpen=false;
        if(Address.IsKeyboardFocused&&Address.Text.Trim().Length>=2){
            typing.Tick-=Suggest;typing.Tick+=Suggest;typing.Start();
        }
    }
    void Suggest(object? sender,EventArgs e){
        typing.Stop();
        if(quitting||!IsActive||!Address.IsKeyboardFocused||profile==null)return;
        Matches.Children.Clear();Matches.Width=Math.Max(180,BoxBorder.ActualWidth-14);
        var term=Q(Address.Text.Trim().ToLowerInvariant());
        var rows=profile.Db.Run($"""
            SELECT url,title FROM (
                SELECT url,title,stamp FROM visits ORDER BY stamp DESC LIMIT 8000
            ) WHERE instr(lower(url),{term}) OR instr(lower(title),{term})
            GROUP BY url ORDER BY max(stamp) DESC LIMIT 6
            """,true);
        foreach(var row in rows){
            string url=row[0];
            if(!Web(url))continue;
            var line=new StackPanel();
            line.Children.Add(new TextBlock{Text=row[1],TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Brushes.White});
            line.Children.Add(new TextBlock{Text=url,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12,Foreground=Paint("#AFB2C4")});
            var b=new Border{Child=line,Tag=url,Background=Brushes.Transparent,Padding=new Thickness(14,7,14,7),CornerRadius=new CornerRadius(8),Cursor=Cursors.Hand};
            b.MouseEnter+=(_,_)=>Highlight(Matches.Children.IndexOf(b));
            b.PreviewMouseLeftButtonDown+=(_,a)=>{a.Handled=true;if(Active is {} t)Navigate(t,url);};
            Matches.Children.Add(b);
        }
        Suggestions.IsOpen=Matches.Children.Count>0;
    }
    void Highlight(int index){
        suggestion=index;
        for(int i=0;i<Matches.Children.Count;i++)((Border)Matches.Children[i]).Background=i==index?Paint("#2D2F39"):Brushes.Transparent;
    }
    void AddressFocus(object sender,KeyboardFocusChangedEventArgs e){BoxBorder.BorderBrush=Paint("#ABB9E8");Address.SelectAll();}
    void AddressBlur(object sender,KeyboardFocusChangedEventArgs e){typing.Stop();Suggestions.IsOpen=false;BoxBorder.BorderBrush=Paint("#2C2C34");Address.Text=Active is {Page:"web"} t?t.Url:"";}
    void AddressMouse(object sender,MouseButtonEventArgs e){if(!Address.IsKeyboardFocused){Address.Focus();e.Handled=true;}}
    void AddressKeys(object sender,KeyEventArgs e){
        if(Active is not {} t)return;
        if(Suggestions.IsOpen&&(e.Key==Key.Down||e.Key==Key.Up)){
            int count=Matches.Children.Count;
            Highlight(suggestion<0?(e.Key==Key.Down?0:count-1):(suggestion+(e.Key==Key.Down?1:-1)+count)%count);
            e.Handled=true;return;
        }
        if(e.Key==Key.Enter&&Address.Text.Trim().Length!=0){
            string url=Suggestions.IsOpen&&suggestion>=0?(string)((Border)Matches.Children[suggestion]).Tag:Input(Address.Text);
            e.Handled=true;Navigate(t,url);
        }
        if(e.Key==Key.Escape){SelectTab(t);e.Handled=true;}
    }
}
