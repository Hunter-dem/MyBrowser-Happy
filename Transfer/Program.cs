using System.Text.Json;
using System.Text.RegularExpressions;
using static Store;

var chrome=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Google","Chrome","User Data");
using var state=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(chrome,"Local State")));
var names=state.RootElement.GetProperty("profile").GetProperty("info_cache");
foreach(var path in Directory.GetDirectories(chrome).Where(p=>Regex.IsMatch(Path.GetFileName(p),@"^(Default|Profile \d+)$")).Order()){
    var profile=Path.GetFileName(path);
    var folder=Path.Combine(Root,profile);
    using var library=new Store(folder);
    string name=profile=="Default"?"Основной":profile.Replace("Profile","Профиль");
    if(names.TryGetProperty(profile,out var person)&&person.TryGetProperty("name",out var label)&&label.GetString() is string n&&!string.IsNullOrWhiteSpace(n)) name=n;
    if(!File.Exists(Path.Combine(folder,"name.txt")))File.WriteAllText(Path.Combine(folder,"name.txt"),name);
    var file=Path.Combine(path,"History");
    if(File.Exists(file)){
        var snapshot=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
        try {
        for(int i=0;;i++){
            var before=File.GetLastWriteTimeUtc(file);
            using(var src=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var dest=File.Create(snapshot))src.CopyTo(dest);
            if(before==File.GetLastWriteTimeUtc(file))break;
            if(i==5)throw new IOException("История меняется во время импорта");
            Thread.Sleep(150);
        }
        var readOnly=new Uri(snapshot).AbsoluteUri+"?mode=ro&immutable=1";
        library.Run($"ATTACH DATABASE {Q(readOnly)} AS old;");
        library.Run("""
            BEGIN;
            INSERT OR IGNORE INTO visits(url,title,stamp,origin)
              SELECT u.url,COALESCE(u.title,''),v.visit_time/1000-11644473600000,v.id
              FROM old.visits v JOIN old.urls u ON u.id=v.url
              WHERE (u.url LIKE 'https://%' OR u.url LIKE 'http://%') AND v.visit_time>11644473600000000
              AND (v.transition & 255) NOT IN (3,4)
              AND instr(substr(u.url,1,instr(substr(u.url,9),'/')+7),'@')=0;
            COMMIT;
            """);
        Console.WriteLine($"{profile}: +{library.Scalar("SELECT changes()")} visits");
        library.Run("DETACH DATABASE old;");
        } finally {File.Delete(snapshot);}
    }
    var marks=Path.Combine(path,"Bookmarks");
    if(File.Exists(marks)){
        using var tree=JsonDocument.Parse(File.ReadAllBytes(marks));
        foreach(var root in tree.RootElement.GetProperty("roots").EnumerateObject()) Import(root.Value);
    }
    Console.WriteLine($"Total: {library.Scalar("SELECT count(*) FROM visits")} visits, {library.Scalar("SELECT count(*) FROM stars")} bookmarks");
    void Import(JsonElement item){
        if(item.TryGetProperty("children",out var list))foreach(var child in list.EnumerateArray())Import(child);
        if(item.TryGetProperty("url",out var url)&&url.GetString() is string s && Web(s)){
            var title=item.GetProperty("name").GetString()??s;
            library.Run($"INSERT OR IGNORE INTO stars(url,title) VALUES({Q(s)},{Q(title)})");
        }
    }
}
