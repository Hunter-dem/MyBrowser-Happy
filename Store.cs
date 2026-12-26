using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;

internal sealed class Store : IDisposable {
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Zatmenie","UserData");
    const string Lib="winsqlite3.dll";
    IntPtr db;
    [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] path,out IntPtr conn,int flags,IntPtr vfs);
    [DllImport(Lib)] static extern int sqlite3_close(IntPtr conn);
    [DllImport(Lib)] static extern int sqlite3_busy_timeout(IntPtr conn,int ms);
    [DllImport(Lib)] static extern int sqlite3_exec(IntPtr conn,byte[] sql,Callback? cb,IntPtr data,out IntPtr error);
    [DllImport(Lib)] static extern void sqlite3_free(IntPtr address);
    delegate int Callback(IntPtr data,int n,IntPtr values,IntPtr names);
    static byte[] Utf(string s)=>Encoding.UTF8.GetBytes(s+"\0");
    public static string Q(string value)=>"'"+value.Replace("\0","").Replace("'","''")+"'";
    public static bool Web(string s)=>Uri.TryCreate(s,UriKind.Absolute,out var u) && (u.Scheme=="http"||u.Scheme=="https") && u.UserInfo.Length==0;
    public Store(string folder){
        Directory.CreateDirectory(folder);
        if(sqlite3_open_v2(Utf(Path.Combine(folder,"library.db")),out db,2|4|64|65536,IntPtr.Zero)!=0) throw new IOException("Не удалось открыть библиотеку");
        sqlite3_busy_timeout(db,5000);
        Run("""
            PRAGMA journal_mode=WAL;
            PRAGMA trusted_schema=OFF;
            CREATE TABLE IF NOT EXISTS visits(id INTEGER PRIMARY KEY AUTOINCREMENT,url TEXT NOT NULL,title TEXT NOT NULL,stamp INTEGER NOT NULL,origin INTEGER UNIQUE);
            CREATE INDEX IF NOT EXISTS recent ON visits(stamp DESC);
            CREATE INDEX IF NOT EXISTS locations ON visits(url);
            CREATE TABLE IF NOT EXISTS stars(id INTEGER PRIMARY KEY AUTOINCREMENT,url TEXT UNIQUE,title TEXT);
            CREATE TABLE IF NOT EXISTS pins(id INTEGER PRIMARY KEY AUTOINCREMENT,url TEXT UNIQUE,title TEXT);
            CREATE TABLE IF NOT EXISTS options(key TEXT PRIMARY KEY,value TEXT);
            """);
    }
    public List<string[]> Run(string sql,bool read=false) {
        List<string[]> rows=new();
        Callback? cb=null;
        if(read)cb=(_,n,values,names)=>{
            var fields=new string[n];
            for(int i=0;i<n;i++)fields[i]=Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(values,i*IntPtr.Size))??"";
            rows.Add(fields);return 0;
        };
        var rc=sqlite3_exec(db,Utf(sql),cb,IntPtr.Zero,out var error);
        if(rc!=0){
            string msg=Marshal.PtrToStringUTF8(error)??"Ошибка SQLite";
            sqlite3_free(error);
            throw new IOException(msg);
        }
        return rows;
    }
    public string Scalar(string sql)=>Run(sql,true).FirstOrDefault()?[0]??"";
    public string Get(string key)=>Scalar($"SELECT value FROM options WHERE key={Q(key)}");
    public void Set(string key,string val)=>Run($"INSERT OR REPLACE INTO options VALUES({Q(key)},{Q(val)})");
    public void Dispose(){if(db!=IntPtr.Zero)sqlite3_close(db);db=IntPtr.Zero;}
}
