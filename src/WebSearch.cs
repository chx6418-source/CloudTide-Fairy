using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// Only provider-supplied tool events and citations establish search status.
// Never fetch arbitrary URLs or turn model-written text into clickable sources.
internal sealed partial class WebSearch
{
    internal sealed class Source {
        public string title {get;set;}
        public string url {get;set;}
    }
    private readonly List<Source> citations=new List<Source>(),results=new List<Source>();
    private volatile bool used,failed,pageRead;
    internal bool ReadLinks {get;private set;}
    internal bool Search {get;private set;}
    internal WebSearch(){Search=true;}
    internal bool ReadPage {get{return pageRead;}}
    internal bool Used {get{return used;}}
    internal string Status {get{return failed?(used?"partial":"failed"):pageRead?"read":used?"searched":"unused";}}
    internal Source[] Sources {get{lock(results)return used?(citations.Count>0?citations:results).ToArray():new Source[0];}}

    internal static bool Supported(Settings profile)
    {
        return Settings.IsDeepSeek(profile.ChatUrl);
    }
    private static readonly Regex Offline=new Regex(
        @"(?:不要|不必|不用|无需|别|禁止|不允许|不准|不)(?:再|去|使用|进行)?(?:联网|上网|网上查|网上搜|网络搜索|搜|检索|查网|读网页|打开链接)|"+
        @"离线回答|(?:仅根据|只根据|只用|凭)(?:上文|原文|记忆)|^/离线",RegexOptions.IgnoreCase);
    private static readonly Regex ExplicitLookup=new Regex(
        @"^(?:请|帮我|麻烦你|请帮我|上网|联网|去网上|在网上){0,4}(?:查一下|查查|查下|查询|搜一下|搜下|搜搜|搜索|检索|搜一搜|查一查)(?!这个词|是什么意思)|\bsearch the web\b",
        RegexOptions.IgnoreCase);
    private static readonly Regex Addresses=new Regex(@"https?://[^\s<>""'，。！？；、（）【】《》“”]+",RegexOptions.IgnoreCase);
    private static bool PublicPage(Uri uri)
    {
        if(uri==null||uri.Scheme!="https"||uri.UserInfo!=""||uri.IsLoopback||!uri.IsDefaultPort ||
            uri.HostNameType!=UriHostNameType.Dns||!uri.Host.Contains("."))return false;
        var host=uri.IdnHost.TrimEnd('.');
        if(Regex.IsMatch(host,@"(?:^|\.)(localhost|local|internal|lan|home|intranet)$",RegexOptions.IgnoreCase))return false;
        var parameters=Uri.UnescapeDataString(uri.Query+uri.Fragment);
        return !Regex.IsMatch(parameters,@"(?:[?&#]|^)[^=&#]*(?:key|secret|password|token|auth|session|signature|sign|code|ticket|credential|jwt|sig)=",RegexOptions.IgnoreCase);
    }
    internal static string Query(string text)
    {
        return MemoryBook.Argument(text,"/搜索","请联网搜索","请帮我联网搜索","帮我联网搜索","联网搜索","联网查一下");
    }
    internal static WebSearch Plan(Settings profile,string text,bool button)
    {
        if(Offline.IsMatch(text))return null;
        bool explicitSearch=button || Query(text)!=null;
        bool supported=Supported(profile);
        if(!explicitSearch && (!profile.AutoWeb || !supported ||
            !String.Equals(profile.Model,"deepseek-flash",StringComparison.OrdinalIgnoreCase)))return null;
        var urls=Addresses.Matches(text);
        if(!explicitSearch && text.Length>2500)return null;
        bool wantsSearch=explicitSearch || ExplicitLookup.IsMatch(text);
        if(!supported)throw new UserError("请先配置 DeepSeek 官方接口以使用联网搜索。");
        foreach(Match item in urls){
            Uri uri;
            if(!Uri.TryCreate(item.Value.TrimEnd(')',']','.',',',';'),UriKind.Absolute,out uri) || !PublicPage(uri))
                throw new UserError("请使用公开的 HTTPS 网页链接，移除登录信息和私密参数。");
        }
        if(urls.Count>10)throw new UserError("一次最多阅读 10 个链接，请分批发送。");
        // Only direct commands bypass the model's decision. Every ordinary turn
        // can ask for a lookup, even when it contains no time or search keywords.
        if(urls.Count==0){
            if(!wantsSearch)return new WebSearch{Offer=true};
            if((Query(text)??text).Length<=128)return new WebSearch{Direct=true};
        }
        return new WebSearch{ReadLinks=urls.Count>0,Search=urls.Count==0||wantsSearch||
            Regex.IsMatch(Addresses.Replace(text," "),@"(?:再|并|另外|同时|顺便)(?:搜索|查找|搜|查|检索)")};
    }
    private static object Get(object item,string key)
    {
        var map=item as Dictionary<string,object>;object result;
        return map!=null && map.TryGetValue(key,out result)?result:null;
    }
    private void Add(object item,List<Source> list)
    {
        string url=Get(item,"url") as string;
        Uri uri;
        if(String.IsNullOrWhiteSpace(url)||url.Length>1024||!Uri.TryCreate(url,UriKind.Absolute,out uri)||!PublicPage(uri))return;
        string title=(Get(item,"title") as string??"").Trim();
        if(title==""||title==url)title=uri.Host;
        if(title.Length>140)title=title.Substring(0,140);
        lock(results) {
            if(list.Count<6 && !list.Any(s=>s.url==uri.AbsoluteUri))list.Add(new Source{url=uri.AbsoluteUri,title=title});
        }
    }
    private void Call(object call)
    {
        string type=Get(call,"type") as string;
        if(type!="deepseek_web_search" && type!="deepseek_read_url")return;
        if((string)Get(call,"status")=="failed"){failed=true;return;}
        if((string)Get(call,"status")!="completed")return;
        used=true;
        if(type=="deepseek_read_url")pageRead=true;
        var page=Get(call,"page");
        if(page!=null)Add(page,results);
        var sources=Get(call,"sources") as object[];
        if(sources!=null)foreach(var item in sources)Add(item,results);
    }
    internal void Read(object choice, object part)
    {
        var ev=Get(choice,"server_tool_event");
        if((string)Get(ev,"type")=="call_completed")Call(Get(ev,"call"));
        var steps=Get(part,"server_tool_calls") as object[];
        if(steps!=null)foreach(var step in steps){
            var calls=Get(step,"calls") as object[];
            if(calls!=null)foreach(var call in calls)Call(call);
        }
        var annotations=Get(part,"annotations") as object[];
        if(annotations!=null)foreach(var note in annotations){
            if((string)Get(note,"type")=="url_citation")Add(Get(note,"url_citation"),citations);
        }
        if(citations.Count>0 && !failed)used=true;
    }
}
