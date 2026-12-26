using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Zatmenie;

public partial class MainWindow {
    Tab? addressOwner;
    string addressPage="";
    const string AddressHelp="Выбери адрес из своего профиля Chrome для входа в Google";

    // Read only the account labels from the matching Chrome profile, on demand.
    // The addresses are not added to browser history, the session or the local database.
    static List<string> ChromeAddresses(string id){
        List<string> found=new();
        if(id.Length==0)return found;
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Google","Chrome","User Data");
        void Add(JsonElement item,string field){
            if(item.ValueKind!=JsonValueKind.Object||!item.TryGetProperty(field,out var v)||v.ValueKind!=JsonValueKind.String)return;
            var email=v.GetString()?.Trim();
            if(string.IsNullOrEmpty(email)||email.Length>254||email.Any(char.IsControl)||
                !MailAddress.TryCreate(email,out var parsed)||parsed.Address!=email)return;
            if(!found.Contains(email,StringComparer.OrdinalIgnoreCase))found.Add(email);
        }
        void Read(string file,Action<JsonElement> extract){
            try{
                using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                using var json=JsonDocument.Parse(input,new JsonDocumentOptions{MaxDepth=256});
                if(json.RootElement.ValueKind==JsonValueKind.Object)extract(json.RootElement);
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException){}
        }
        Read(Path.Combine(folder,id,"Preferences"),root=>{
            if(root.TryGetProperty("account_info",out var list)&&list.ValueKind==JsonValueKind.Array)
                foreach(var item in list.EnumerateArray())Add(item,"email");
        });
        if(found.Count==0)Read(Path.Combine(folder,"Local State"),root=>{
            if(root.TryGetProperty("profile",out var profiles)&&profiles.TryGetProperty("info_cache",out var cache)
                &&cache.TryGetProperty(id,out var item))Add(item,"user_name");
        });
        return found;
    }

    static bool IdentifierPage(string url){
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!uri.IsDefaultPort||
            uri.IdnHost!="accounts.google.com"||uri.UserInfo.Length!=0)return false;
        string path=uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
        return path.EndsWith("/identifier",StringComparison.Ordinal)||
               path is "/servicelogin" or "/signin" or "/interactivelogin" or "/login";
    }

    void HideAddresses(){
        AccountBar.Visibility=Visibility.Collapsed;
        AccountAddresses.Children.Clear();
        addressOwner=null;addressPage="";
    }

    void ToggleAddresses(object sender,RoutedEventArgs e)=>ExpandAddresses(AccountList.Visibility!=Visibility.Visible);
    void ExpandAddresses(bool expanded){
        AccountList.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
        AccountToggle.Content=expanded?"Свернуть":"Выбрать адрес";
        AccountPrompt.Text=expanded?AddressHelp:"Адреса Google из текущего профиля Chrome";
    }

    void UpdateAddresses(Tab tab){
        if(full||tab.Dead||tab.Page!="web"||tab.Core==null||tab.Url!=tab.Core.Source||!IdentifierPage(tab.Url)){
            if(addressOwner!=null)HideAddresses();
            return;
        }
        if(tab==addressOwner&&addressPage==tab.Url)return;
        HideAddresses();
        addressOwner=tab;addressPage=tab.Url;
        var addresses=ChromeAddresses(ChromeProfile(tab));
        if(addresses.Count==0)return;
        foreach(var email in addresses){
            var b=new Button{
                Content=new TextBlock{Text=email,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=320},
                FontFamily=new FontFamily("Segoe UI"),FontSize=13.5,Width=double.NaN,Height=34,
                Margin=new Thickness(0,3,7,5),Padding=new Thickness(14,0,14,0),
                Background=Paint("#22232C"),Foreground=Paint("#E7E8FC"),
                ToolTip="Подставить в поле Google · "+email
            };
            b.Click+=(_,_)=>FillAddress(tab,email);
            AccountAddresses.Children.Add(b);
        }
        ExpandAddresses(true);
        AccountBar.Visibility=Visibility.Visible;
    }

    // One explicit click supplies one identifier. No form submission or password access.
    async void FillAddress(Tab tab,string email){
        var page=addressPage;
        if(tab!=Active||tab!=addressOwner||tab.Dead||tab.Core==null||tab.Core.Source!=page||!IdentifierPage(page))return;
        var value=JsonSerializer.Serialize(email);
        var url=JsonSerializer.Serialize(page);
        string result="";
        try{
            result=await tab.Core.ExecuteScriptAsync($$"""
            (()=>{
                if (window!==window.top || location.origin!=='https://accounts.google.com' ||
                    location.href!=={{url}}) return false;
                const field=document.querySelector('input#identifierId, input[type="email"][autocomplete~="username"]');
                if (!field || !['email','text'].includes(field.type) || field.disabled || field.readOnly ||
                    !field.getClientRects().length || field.matches('[aria-hidden=true]')) return false;
                field.focus();
                const write=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;
                write.call(field,{{value}});
                field.dispatchEvent(new Event('input',{bubbles:true}));
                field.dispatchEvent(new Event('change',{bubbles:true}));
                return field.value==={{value}};
            })()
            """);
        }catch(Exception ex) when(ex is InvalidOperationException or COMException){ }
        if(quitting||tab.Dead||tab!=Active||tab!=addressOwner||page!=addressPage)return;
        if(result=="true"){
            ExpandAddresses(false);
            AccountPrompt.Text="Адрес подставлен · Нажми «Далее» на странице Google";
            tab.Web?.Focus();
        }else AccountPrompt.Text="Не нашёл поле для почты · Дождись загрузки формы или введи адрес вручную";
    }
}
