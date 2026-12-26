using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using static Store;

namespace Zatmenie;
public partial class MainWindow {
    static readonly Lazy<string> Luch=new(()=>{
        using var js=new StreamReader(typeof(App).Assembly.GetManifestResourceStream("Luch.js")!);
        return js.ReadToEnd();
    });
    static async Task<CoreWebView2?> Prepare(Tab t){
        if(t.Core!=null)return t.Core;
        var env=await (t.P.Env??=CoreWebView2Environment.CreateAsync(null,Path.Combine(t.P.Folder,"Engine")));
        if(t.Dead)return null;
        if(t.Web==null){
            t.Web=NewView();t.Host.Surface.Children.Add(t.Web);
            if(t==t.Host.Active&&t.Page=="web")t.Web.Visibility=Visibility.Visible;
        }
        var view=t.Web;
        await view.EnsureCoreWebView2Async(env);
        if(t.Dead)return null;
        if(t.Core!=null)return t.Core;
        var c=t.Core=view.CoreWebView2;
        Note(t,"ДВИЖОК","WebView2 "+env.BrowserVersionString);
        c.Profile.PreferredColorScheme=CoreWebView2PreferredColorScheme.Dark;
        c.Settings.AreHostObjectsAllowed=false;
        c.Settings.IsWebMessageEnabled=false;
        if(t.Opener==null)AttachFilter(t,c,env);
        c.DOMContentLoaded+=async (_,_)=>{
            if(t.Dead||!c.Source.StartsWith("https://html.duckduckgo.com/html",StringComparison.OrdinalIgnoreCase))return;
            try{await c.ExecuteScriptAsync(Luch.Value);}
            catch(InvalidOperationException){/* A navigation may replace the document. */}
            catch(COMException){/* The original results stay available. */}
        };
        c.NavigationStarting+=(_,a)=>{
            if(t.Dead||t.Core!=c)return;
            if(!Web(a.Uri)&&!AllowedLocal(t,a.Uri)&&a.Uri!="about:blank"&&!a.Uri.StartsWith("blob:https://",StringComparison.OrdinalIgnoreCase)){
                Note(t,"ПЕРЕХОД","Пропущена неподдерживаемая схема");
                a.Cancel=true;return;
            }
            SetFilterPage(t,a.Uri,!a.IsRedirected);
            if(!a.IsRedirected)t.StartedAt=Environment.TickCount64;
            Note(t,SoundCloudReturn(a.Uri)?"ВХОД":"ПЕРЕХОД",
                SoundCloudReturn(a.Uri)?"Ответ авторизации SoundCloud":a.IsRedirected?"Переадресация":"Загрузка",a.Uri);
            t.Host.BeginLoading(t,a.NavigationId);t.Visit=0;
            if(t.Host.Active==t)t.Host.RefreshUI();
        };
        c.SourceChanged+=(_,a)=>{
            if(t.Dead||t.Core!=c)return;
            t.Url=c.Source;
            SetFilterPage(t,t.Url,false);
            t.Host.Remember(t.P);
            if(a.IsNewDocument){t.Label=t.Url;t.Picture.Source=t.Host.Icon;}
            if(t.Page=="web"){t.Text.Text=t.Label;if(t==t.Host.Active)t.Host.RefreshUI();}
        };
        c.HistoryChanged+=(_,_)=>{if(!t.Dead&&t.Core==c&&t==t.Host.Active)t.Host.RefreshUI();};
        c.NavigationCompleted+=(_,a)=>{
            if(t.Dead||t.Core!=c||t.Navigation!=a.NavigationId)return;
            t.Host.EndLoading(t,a.IsSuccess);t.Url=c.Source;
            SetFilterPage(t,t.Url,false);
            string status=a.IsSuccess?"Завершено":a.WebErrorStatus.ToString();
            Note(t,a.IsSuccess&&a.HttpStatusCode<400?"ЗАГРУЗКА":a.WebErrorStatus==CoreWebView2WebErrorStatus.OperationCanceled?"ОТМЕНА":"ОШИБКА",
                $"HTTP {a.HttpStatusCode} · {status} · {Environment.TickCount64-t.StartedAt} мс");
            t.Host.Label(t);
            if(a.IsSuccess&&RestorableWeb(t.Url)){
                try{
                    var db=t.P.Db;
                    db.Run($"INSERT INTO visits(url,title,stamp) VALUES({Q(t.Url)},{Q(t.Label)},{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()})");
                    t.Visit=long.Parse(db.Scalar("SELECT last_insert_rowid()"));
                }catch(IOException ex){t.Host.Dispatcher.InvokeAsync(()=>t.Host.Fail(ex));}
            }
            if(t==t.Host.Active)t.Host.RefreshUI();
        };
        c.DocumentTitleChanged+=(_,_)=>{
            if(t.Dead||t.Core!=c)return;t.Host.Label(t);
            if(t.Visit!=0&&t.Url==c.Source&&RestorableWeb(t.Url)){
                try{t.P.Db.Run($"UPDATE visits SET title={Q(t.Label)} WHERE id={t.Visit}");}
                catch(IOException ex){Note(t,"ОШИБКА","История · "+BrowserLog.Error(ex));}
            }
        };
        c.FaviconChanged+=async (_,_)=>{
            try{
                if(t.Dead)return;
                string url=c.Source;
                using var stream=await c.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if(!t.Dead&&t.Page=="web"&&url==c.Source&&stream!=null){
                    var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth=32;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();t.Picture.Source=bitmap;
                }
            }catch(Exception){if(!t.Dead)t.Picture.Source=t.Host.Icon;}
        };
        c.FrameNavigationCompleted+=(_,a)=>{
            if(t.Dead||t.Core!=c||a.WebErrorStatus==CoreWebView2WebErrorStatus.OperationCanceled)return;
            if(!a.IsSuccess||a.HttpStatusCode>=400)
                Note(t,"ОШИБКА",$"Встроенная страница · HTTP {a.HttpStatusCode} · {a.WebErrorStatus}");
        };
        c.NewWindowRequested+=(_,a)=>{if(!t.Dead&&t.Core==c)t.Host.OpenPopup(t,a);else a.Handled=true;};
        c.WindowCloseRequested+=(_,_)=>{if(t.Core==c)t.Host.RequestPopupClose(t);};
        c.ContainsFullScreenElementChanged+=(_,_)=>{
            if(t==t.Host.Active&&t.Page=="web"&&t.Host.full!=c.ContainsFullScreenElement)t.Host.Fullscreen();
        };
        c.DownloadStarting+=(_,a)=>{
            if(t.Dead)return;
            Note(t,"СКАЧИВАНИЕ","Начало");
            t.Host.DownloadButton.Foreground=Paint("#ACCAFF");
            a.DownloadOperation.StateChanged+=(s,_)=>{
                if(!t.Host.quitting&&s is CoreWebView2DownloadOperation d&&d.State!=CoreWebView2DownloadState.InProgress){
                    Note(t,d.State==CoreWebView2DownloadState.Completed?"СКАЧИВАНИЕ":"ОШИБКА",d.State.ToString());
                    t.Host.DownloadButton.Foreground=Paint("#D8D9DF");
                }
            };
        };
        c.ProcessFailed+=(_,a)=>t.Host.HandleFailure(t,c,a);
        await UpdatePlayerRules(t,c);
        if(t.Dead||c!=t.Core)return null;
        return c;
    }
    void Label(Tab t){
        string title=t.Core!.DocumentTitle.Trim();
        t.Label=string.IsNullOrEmpty(title)?t.Url:title;
        Remember(t.P);
        if(t.Page=="web"){
            t.Frame.ToolTip=t.Text.Text=t.Label;
        }
    }
    async void Navigate(Tab t,string url,bool restoring=false){
        if(t.Dead||(!Web(url)&&!AllowedLocal(t,url)))return;
        long request=++t.Request;
        t.Url=url;t.Page="web";t.IsDownloads=false;
        if(!restoring)t.Label="Загрузка…";
        BeginLoading(t,null);Remember(t.P);
        if(Active==t){
            if(restoring)RefreshUI(true);
            else{Keyboard.ClearFocus();SelectTab(t);}
        }
        try{
            var c=await Prepare(t);
            if(c==null||t.Request!=request||!t.Busy)return;
            c.Navigate(url);if(t.Host.Active==t&&t.Page=="web")t.Web!.Focus();
        }catch(Exception ex){if(!t.Dead&&t.Request==request){t.Host.EndLoading(t,false);t.Host.Page(t,"home");t.Host.Fail(ex);}}
    }
    void Back(Tab t){
        if(t.Page!="web"){Page(t,"home");return;}
        if(t.Core?.CanGoBack==true)t.Core.GoBack();
        else if(t.FromHome)Page(t,"home");
    }
    void Forward(Tab t){
        if(t.Page!="web"&&t.Core!=null)Page(t,"web");
        else if(t.Core?.CanGoForward==true)t.Core.GoForward();
    }
    void Star(Tab t){
        if(t.Page!="web"||!Web(t.Url))return;
        var db=t.P.Db;
        if(db.Scalar($"SELECT id FROM stars WHERE url={Q(t.Url)}")!="")db.Run($"DELETE FROM stars WHERE url={Q(t.Url)}");
        else db.Run($"INSERT OR IGNORE INTO stars(url,title) VALUES({Q(t.Url)},{Q(t.Label)})");
        RefreshUI();
    }
    void Library(string page){
        if(profile==null)return;
        var t=profile.Tabs.FirstOrDefault(b=>b.Page==page)??AddTab(profile,false);
        t.Page=page;SelectTab(t);
    }
    void Downloads(Tab t){
        try{
            if(t.Page=="web"&&t.Core!=null){
                if(t.Core.IsDefaultDownloadDialogOpen)t.Core.CloseDefaultDownloadDialog();else t.Core.OpenDefaultDownloadDialog();
            }else{
                var dl=AddTab(t.P,false);
                dl.Url="about:blank";dl.Label="Загрузки";dl.Page="web";dl.IsDownloads=true;
                SelectTab(dl);
                OpenDownloadsOnTab(dl);
            }
        }catch(Exception ex){Fail(ex);}
    }
    async void OpenDownloadsOnTab(Tab dl){
        try{
            var core=await Prepare(dl);
            if(core==null||dl!=dl.Host.Active)return;
            await Dispatcher.InvokeAsync(()=>{
                if(!dl.Dead&&dl==dl.Host.Active&&dl.Page=="web"&&dl.IsDownloads)core.OpenDefaultDownloadDialog();
            },System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }catch(Exception ex){if(!dl.Dead)dl.Host.Fail(ex);}
    }
    void Menu(){
        var menu=new ContextMenu{Template=(ControlTemplate)FindResource("BrowserMenu"),
            PlacementTarget=MenuButton,Placement=PlacementMode.Bottom,Background=Paint("#1C1C22"),
            Foreground=Brushes.White,BorderBrush=Paint("#383940"),Padding=new Thickness(5),MinWidth=304};
        void Item(string text,string key,Action action){
            var i=new MenuItem{Header=text,InputGestureText=key,Style=(Style)FindResource(typeof(MenuItem))};
            i.Click+=(_,_)=>action();menu.Items.Add(i);
        }
        Item("Новая вкладка","Ctrl+T",()=>AddTab());
        Item("Вернуть вкладку","Ctrl+Shift+T",Reopen);
        if(Active is {} tab)AddFilterMenu(menu,tab);
        Item("Закладки","Ctrl+Shift+O",()=>Library("stars"));
        Item("История","Ctrl+H",()=>Library("history"));
        Item("Загрузки","Ctrl+J",()=>Downloads(Active!));
        Item("Журнал","Ctrl+Shift+L",OpenJournal);
        Item("Открыть сайт в Chrome","",()=>OpenChrome(Active!,Active?.Page=="web"?Active.Url:Accounts));
        Item("Во весь экран","F11",Fullscreen);
        Item("Сменить профиль","",Choose);
        Item("Выйти",windows.Count>1?"":"Alt+F4",ExitAll);
        menu.IsOpen=true;
    }
    void Reopen(){
        if(profile?.Closed.TryPop(out var url)==true)Navigate(AddTab(),url);
    }
    void Clicked(object sender,RoutedEventArgs e){
        if(sender==ExitButton){Close();return;}
        if(sender==MinButton){WindowState=WindowState.Minimized;return;}
        if(sender==MaxButton){WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;return;}
        if(Active is not {} t)return;
        if(sender==NewButton)AddTab();
        if(sender==HomeButton)Page(t,"home");
        if(sender==Person)Choose();
        if(sender==GoogleButton)Navigate(t.Page=="home"?t:AddTab(),Accounts);
        if(sender==BackButton)Back(t);
        if(sender==ForwardButton)Forward(t);
        if(sender==RefreshButton){if(t.Page!="web")Local(t);else if(t.Busy)StopLoading(t);else t.Core?.Reload();}
        if(sender==StarButton)Star(t);
        if(sender==DownloadButton)Downloads(t);
        if(sender==MenuButton)Menu();
    }
    void Shortcut(object sender,KeyEventArgs e){
        if(e.Handled||Active is not {} t||profile==null)return;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.Escape&&drag!=null){
            FinishDrag(false);e.Handled=true;return;
        }
        var mods=Keyboard.Modifiers;var ctrl=ModifierKeys.Control;
        Action? action=null;
        if(mods==ctrl)action=key switch{
            Key.L=>()=>{Address.Focus();Address.SelectAll();},
            Key.T=>()=>AddTab(),Key.W=>()=>CloseTab(t),
            Key.H=>()=>Library("history"),Key.J=>()=>Downloads(t),Key.D=>()=>Star(t),
            Key.R=>()=>t.Core?.Reload(),Key.Tab=>()=>Cycle(1),
            _=>null};
        if(mods==(ctrl|ModifierKeys.Shift))action=key switch{
            Key.T=>Reopen,Key.O=>()=>Library("stars"),Key.L=>OpenJournal,Key.Tab=>()=>Cycle(-1),_=>null};
        if(mods==ModifierKeys.Alt)action=key switch{Key.Left=>()=>Back(t),Key.Right=>()=>Forward(t),Key.Home=>()=>Page(t,"home"),_=>null};
        if(mods==ModifierKeys.None)action=key switch{
            Key.F11=>Fullscreen,Key.F5=>()=>{if(t.Page=="web")t.Core?.Reload();else Local(t);},
            Key.Escape when full=>Fullscreen,
            Key.Escape when t.Busy&&t.Page=="web"&&!Address.IsKeyboardFocused=>()=>{if(t.Busy)StopLoading(t);},_=>null};
        if(mods==ctrl&&key>=Key.D1&&key<=Key.D9){
            int index=key==Key.D9?profile.Tabs.Count-1:key-Key.D1;
            if(index<profile.Tabs.Count)action=()=>SelectTab(t.P.Tabs[index]);
        }
        if(action!=null){e.Handled=true;Dispatcher.InvokeAsync(()=>{if(!t.Dead&&Active==t)action();});}
    }
    void Cycle(int step){
        var tabs=profile!.Tabs;SelectTab(tabs[(tabs.IndexOf(Active!)+step+tabs.Count)%tabs.Count]);
    }
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr handle,int attribute,ref int value,int size);
    void WindowChanged(object? sender,EventArgs e){
        if(FrameGrid==null)return;
        if(LoadStrip!=null&&FinishLine!=null)SyncBeam();
        int on=1;var hwnd=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if(hwnd!=IntPtr.Zero)DwmSetWindowAttribute(hwnd,20,ref on,4);
        FrameGrid.Margin=new Thickness(WindowState==WindowState.Maximized&&!full?SystemParameters.WindowResizeBorderThickness.Left+SystemParameters.WindowNonClientFrameThickness.Left/2:0);
        MaxButton.Content=WindowState==WindowState.Maximized?"\uE923":"\uE922";
    }
    void Fullscreen(){
        full=!full;
        var chrome=System.Windows.Shell.WindowChrome.GetWindowChrome(this);
        if(chrome.IsFrozen){chrome=(System.Windows.Shell.WindowChrome)chrome.Clone();System.Windows.Shell.WindowChrome.SetWindowChrome(this,chrome);}
        chrome.CaptionHeight=full?0:38;
        TopStrip.Visibility=Tools.Visibility=full?Visibility.Collapsed:Visibility.Visible;
        if(Active is {} tab)UpdateAddresses(tab);
        if(full){saved=WindowState;WindowState=WindowState.Normal;ResizeMode=ResizeMode.NoResize;WindowState=WindowState.Maximized;}
        else{WindowState=WindowState.Normal;ResizeMode=ResizeMode.CanResize;WindowState=saved;}
        WindowChanged(this,EventArgs.Empty);
    }
}
