using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;

namespace Zatmenie;

// Strict subset of EasyList. Unsupported syntax must never broaden a blocking rule.
// Remote lists supply data only, not executable scripts or style sheets.
sealed class SrezRules {
    record Filter(string Prefix,bool Allow,int Party,string[] Scope,string[] Types);
    readonly HashSet<string> blocked=new(StringComparer.Ordinal);
    readonly Dictionary<string,List<Filter>> conditional=new(StringComparer.Ordinal);
    public int Count {get;private set;}
    public DateTime Updated {get;private set;}=DateTime.UtcNow;
    static readonly string[] BuiltIn={
        "doubleclick.net","googlesyndication.com","googleadservices.com","adservice.google.com",
        "adnxs.com","adsystem.com","amazon-adsystem.com","adform.net","adsrvr.org",
        "ads.pubmatic.com","rubiconproject.com","ads.yahoo.com","ads.twitter.com",
        "ads.linkedin.com","ads.tiktok.com","ad.mail.ru","ads.vk.com","adfox.ru",
        "an.yandex.ru","an.yandex.com","yandexadexchange.net","ads.betweendigital.com",
        "ads.youtube.com","ads-api.twitter.com","adserver.adtech.de","ads.soundcloud.com"
    };
    public SrezRules(){
        foreach(var h in BuiltIn)if(blocked.Add(h))Count++;
    }
    static bool Domain(string host)=>host.Length is >=4 and <=253 && host.Contains('.') &&
        !host.StartsWith('.')&&!host.EndsWith('.')&& !host.Contains("..")&&
        host.All(ch=>char.IsAsciiLetterOrDigit(ch)||ch is '-' or '.');
    static bool Under(string host,string parent)=>host==parent||
        (host.Length>parent.Length && host[host.Length-parent.Length-1]=='.'&&host.EndsWith(parent,StringComparison.Ordinal));
    static string Kind(CoreWebView2WebResourceContext c)=>c switch{
        CoreWebView2WebResourceContext.Image=>"image",
        CoreWebView2WebResourceContext.Script=>"script",
        CoreWebView2WebResourceContext.Stylesheet=>"stylesheet",
        CoreWebView2WebResourceContext.Media=>"media",
        CoreWebView2WebResourceContext.Document=>"subdocument",
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch=>"xmlhttprequest",
        CoreWebView2WebResourceContext.Font=>"font",
        CoreWebView2WebResourceContext.Ping=>"ping",
        _=>"other"
    };
    static bool Applies(string[] options,string value,bool host){
        bool restricted=false,match=false;
        foreach(var opt in options){
            bool negative=opt.StartsWith('~');
            var key=negative?opt[1..]:opt;
            if(!negative)restricted=true;
            if(host?Under(value,key):value==key){
                if(negative)return false;
                match=true;
            }
        }
        return !restricted||match;
    }
    public bool Block(Uri uri,string site,CoreWebView2WebResourceContext context){
        string host=uri.IdnHost;
        if(site.Length==0||host.Length==0||uri.IsLoopback)return false;
        bool first=Under(host,site)||Under(site,host);
        bool deny=false;
        string path=uri.AbsolutePath;
        if(Under(site,"youtube.com")||Under(site,"youtube-nocookie.com")){
            if(Under(host,"youtube.com")||host=="youtubei.googleapis.com"){
                if(path.StartsWith("/pagead/",StringComparison.Ordinal)||
                   path.StartsWith("/api/stats/ads",StringComparison.Ordinal)||
                   path.StartsWith("/youtubei/v1/player/ad_break",StringComparison.Ordinal)||
                   path.StartsWith("/get_midroll_info",StringComparison.Ordinal))return true;
            }
            // Never interrupt the video/audio CDN itself.
            if(Under(host,"googlevideo.com")||Under(host,"ytimg.com"))return false;
        }
        if(host==site&&(path.StartsWith("/wp-content/plugins/advanced-ads/public/assets/js/ads",StringComparison.OrdinalIgnoreCase)||
            path.StartsWith("/ads/banner/",StringComparison.OrdinalIgnoreCase)))deny=true;
        for(string h=host;;){
            if(!first&&blocked.Contains(h))deny=true;
            if(conditional.TryGetValue(h,out var rules)){
                foreach(var rule in rules){
                    if(rule.Party==1&&first||rule.Party==-1&&!first)continue;
                    if(first&&rule.Prefix.Length==0&&!rule.Allow&&rule.Scope.Length==0)continue;
                    if(rule.Prefix.Length>0&&!uri.PathAndQuery.StartsWith(rule.Prefix,StringComparison.OrdinalIgnoreCase))continue;
                    if(rule.Scope.Length>0&&!Applies(rule.Scope,site,true))continue;
                    if(rule.Types.Length>0&&!Applies(rule.Types,Kind(context),false))continue;
                    if(rule.Allow)return false;
                    deny=true;
                }
            }
            int next=h.IndexOf('.');
            if(next<0||next==h.LastIndexOf('.'))break;
            h=h[(next+1)..];
        }
        return deny;
    }
    void Parse(string line){
        if(line.Length is <6 or >2048)return;
        bool allow=line.StartsWith("@@",StringComparison.Ordinal);
        if(allow)line=line[2..];
        if(!line.StartsWith("||",StringComparison.Ordinal))return;
        int split=line.IndexOf('$');
        string address=line[2..(split<0?line.Length:split)].ToLowerInvariant();
        int slash=address.IndexOf('/');
        if(slash<0&&!address.EndsWith('^'))return;
        string host=slash<0?address[..^1]:address[..slash];
        if(!Domain(host))return;
        string prefix=slash<0?"":address[slash..];
        if(prefix.Length!=0&&(prefix.Length<3||prefix.IndexOfAny(['^','*','|','#','\\',' '])>=0))return;
        if(!allow&&prefix==""&&split<0){
            if(blocked.Add(host))Count++;
            return;
        }
        int party=0;
        string[] domains=[];
        List<string> types=[];
        if(split>=0)foreach(string token in line[(split+1)..].ToLowerInvariant().Split(',')){
            if(token is "third-party" or "3p")party=1;
            else if(token is "~third-party" or "1p")party=-1;
            else if(token.StartsWith("domain=",StringComparison.Ordinal)){
                domains=token[7..].Split('|');
                if(domains.Any(d=>!Domain(d.TrimStart('~'))))return;
            }else if(token.TrimStart('~') is "image" or "media" or "script" or "xmlhttprequest" or "font" or "subdocument" or "stylesheet" or "ping" or "other")types.Add(token);
            else return;
        }
        if(!conditional.TryGetValue(host,out var list))conditional[host]=list=new();
        if(list.Count>=1500)return;
        list.Add(new Filter(prefix,allow,party,domains,types.ToArray()));Count++;
    }

    sealed record Feed(string Name,string Url,int Min,int Days);
    static readonly Feed[] feeds=[
        new("easylist","https://easylist.to/easylist/easylist.txt",15000,4),
        new("ruadlist","https://easylist-downloads.adblockplus.org/ruadlist.txt",1500,2)
    ];
    static readonly string folder=Path.Combine(Store.Root,"Filters");
    static readonly HttpClient http=new(new HttpClientHandler{
        UseCookies=false,AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
    }){Timeout=TimeSpan.FromSeconds(35),MaxResponseContentBufferSize=12*1024*1024};
    static string Cache(Feed f)=>Path.Combine(folder,f.Name+".txt");
    static string Embedded(Feed f){
        using var stream=typeof(App).Assembly.GetManifestResourceStream(f.Name+".txt.gz")!;
        using var unzip=new GZipStream(stream,CompressionMode.Decompress);
        using var reader=new StreamReader(unzip);
        return reader.ReadToEnd();
    }
    static bool Acceptable(string data,Feed feed){
        if(!data.StartsWith("[Adblock",StringComparison.Ordinal)||data.Length>12*1024*1024||data.Contains('\0'))return false;
        using var lines=new StringReader(data);
        int simple=0;
        while(lines.ReadLine() is {} line)
            if(line.StartsWith("||",StringComparison.Ordinal)&&line.EndsWith('^')&&Domain(line[2..^1])&&++simple>=feed.Min)return true;
        return false;
    }
    public static async Task<SrezRules> Load(bool update,CancellationToken cancel){
        var rules=new SrezRules();
        foreach(var feed in feeds){
            string path=Cache(feed),data="";
            DateTime stamp=File.GetLastWriteTimeUtc(typeof(App).Assembly.Location);
            try{
                if(File.Exists(path)&&new FileInfo(path).Length<=12*1024*1024){
                    var cached=File.ReadAllText(path);
                    if(Acceptable(cached,feed)){data=cached;stamp=File.GetLastWriteTimeUtc(path);}
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            if(update&&DateTime.UtcNow-stamp>=TimeSpan.FromDays(feed.Days)){
                try{
                    var fresh=await http.GetStringAsync(feed.Url,cancel).ConfigureAwait(false);
                    if(Acceptable(fresh,feed)){
                        Directory.CreateDirectory(folder);
                        File.WriteAllText(path+".new",fresh,Encoding.UTF8);
                        File.Move(path+".new",path,true);
                        data=fresh;stamp=DateTime.UtcNow;
                    }
                }catch(Exception e) when(e is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException){
                    cancel.ThrowIfCancellationRequested();
                }
            }
            if(data=="")data=Embedded(feed);
            if(stamp<rules.Updated)rules.Updated=stamp;
            using var reader=new StringReader(data);
            bool skip=false;
            while(reader.ReadLine() is {} line){
                if(line.StartsWith("!#if ",StringComparison.Ordinal)){skip=true;continue;}
                if(line.StartsWith("!#endif",StringComparison.Ordinal)){skip=false;continue;}
                if(!skip)rules.Parse(line);
            }
        }
        return rules;
    }
}
