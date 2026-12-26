using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Zatmenie;

// Callers pass fixed event names, numeric values and runtime enums only.
// Never persist exception messages, URLs, page titles, form text, cookies or headers.
internal sealed class BrowserLog(string folder) {
    readonly object gate=new();
    readonly string file=Path.Combine(folder,"events.log");
    readonly string previous=Path.Combine(folder,"events.previous.log");
    readonly string marker=Path.Combine(folder,"session.active");
    const int limit=1024*1024;
    internal event Action<string>? Added;
    bool started;
    internal void Start(){
        if(started)return;
        started=true;
        if(File.Exists(marker))Write("СБОЙ","У прошлого запуска нет отметки о штатном завершении");
        try{File.WriteAllText(marker,DateTime.UtcNow.ToString("O"));}catch(IOException){}catch(UnauthorizedAccessException){}
        Write("СЕАНС",$"Профиль открыт · Windows {Environment.OSVersion.Version} · .NET {Environment.Version}");
    }
    internal void Finish(){
        if(!started)return;
        Write("СЕАНС","Окно браузера закрыто");
        try{File.Delete(marker);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static string Host(string? url){
        if(!Uri.TryCreate(url,UriKind.Absolute,out var u))return "—";
        if(u.Scheme is not ("http" or "https"))return u.IsFile?"HTML":"—";
        return u.IdnHost;
    }
    internal static string Error(Exception ex){
        var root=ex.GetBaseException();
        var frames=new StackTrace(root,false).GetFrames().Select(f=>f.GetMethod())
            .Where(m=>m?.DeclaringType?.Namespace=="Zatmenie").Take(4)
            .Select(m=>m!.DeclaringType!.Name+"."+m.Name);
        return $"{root.GetType().Name} 0x{root.HResult:X8} {string.Join(" → ",frames)}";
    }
    internal void Write(string kind,string message){
        string line=$"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}   {kind,-9}   {message}";
        try{
            lock(gate){
                if(File.Exists(file)&&new FileInfo(file).Length>limit)File.Move(file,previous,true);
                File.AppendAllText(file,line+Environment.NewLine);
            }
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            line="ОШИБКА   Не удалось записать журнал · "+Error(ex);
        }
        Added?.Invoke(line);
    }
    internal List<string> Read(){
        List<string> entries=new();
        lock(gate){
            foreach(var path in new[]{previous,file}){
                try{if(File.Exists(path))entries.AddRange(File.ReadLines(path));}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){entries.Add("ОШИБКА   Чтение · "+Error(ex));}
            }
        }
        return entries;
    }
}

public partial class MainWindow {
    LogWindow? journal;
    volatile BrowserLog? currentLog;
    void OpenJournal(){
        if(profile==null)return;
        if(journal!=null){
            if(journal.WindowState==WindowState.Minimized)journal.WindowState=WindowState.Normal;
            journal.Activate();return;
        }
        journal=new LogWindow(profile.Log,profile.Name){Owner=this};
        journal.Closed+=(_,_)=>journal=null;
        journal.Show();
    }
    void OnFatal(object sender,UnhandledExceptionEventArgs args){
        if(args.ExceptionObject is Exception ex)currentLog?.Write("СБОЙ","Завершение процесса · "+BrowserLog.Error(ex));
    }
    void OnDispatcherFailure(object sender,DispatcherUnhandledExceptionEventArgs args){
        currentLog?.Write("СБОЙ","Интерфейс · "+BrowserLog.Error(args.Exception));
    }
    static void Note(Tab t,string kind,string action,string? url=null){
        t.P.Log.Write(kind,$"#{t.Number}   {BrowserLog.Host(url??t.Url)}   {action}");
    }
    static bool EngineGone(Exception e)=>e is COMException or InvalidOperationException;
    void ReleaseView(Tab t){
        var view=t.Web;
        if(view==null)return;
        t.Core=null;t.Web=null;
        t.PlayerScript=null;
        try{Surface.Children.Remove(view);}
        catch(Exception ex) when(EngineGone(ex)){Note(t,"ОШИБКА","Отсоединение · "+BrowserLog.Error(ex));}
        try{view.Dispose();}
        catch(Exception ex) when(EngineGone(ex)){Note(t,"ОШИБКА","Закрытие · "+BrowserLog.Error(ex));}
    }
}
