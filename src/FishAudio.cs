using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class FishService
{
    // The cloud origin is fixed. Local URLs never receive the cloud credential,
    // even if the voice picker is used while Fairy is in a different mode.
    internal static Uri Endpoint(Settings settings,bool local)
    {
        if(!local){
            if(String.IsNullOrWhiteSpace(settings.FishKey))throw new UserError("请先填写 Fish Audio 云端密钥。");
            return new Uri("https://api.fish.audio/v1/tts");
        }
        var uri=Settings.Endpoint(settings.FishServer,"");
        string path=uri.AbsolutePath.TrimEnd('/');
        if(path=="")path="/v1/tts";
        if(path=="/v1")path+="/tts";
        if(path!="/v1/tts" && path!="/generate" && path!="/v1/audio/speech")
            throw new UserError("本机地址请使用 /v1/tts、/generate 或 /v1/audio/speech。");
        return new Uri(uri.GetLeftPart(UriPartial.Authority)+path);
    }
    internal static string Voice(Settings s)
    {
        string voice=((s.FishLocal?s.FishLocalVoice:s.FishVoice)??"").Trim();
        string who=s.Contact==null?"Fairy":s.Contact.Name;
        if(voice.Length==0)throw new UserError("请选择「"+who+"」的 Fish "+(s.FishLocal?"本机":"云端")+"音色。");
        if(!s.FishLocal){
            var link=Regex.Match(voice,@"\Ahttps://(?:www\.)?fish\.audio/(?:[a-z]{2}(?:-[a-z]{2})?/)?(?:m|model)/([a-z0-9_-]+)/?(?:[?#].*)?\z",RegexOptions.IgnoreCase);
            if(link.Success)voice=link.Groups[1].Value;
            if(!Regex.IsMatch(voice,@"\A[a-zA-Z0-9_-]{1,160}\z"))throw new UserError("请填写 Fish 音色 ID 或 fish.audio/m/ 音色链接。");
        }else{
            bool file=Endpoint(s,true).AbsolutePath=="/generate" &&
                Regex.IsMatch(voice,@"\A[A-Za-z]:[\\/][^:*?""<>|\x00-\x1f]+\.s2voice\z",RegexOptions.IgnoreCase);
            if(!file && (voice.Length>255 || !Regex.IsMatch(voice,@"\A[\p{L}\p{N}_ .-]+\z") || voice.Contains("..") || voice=="."))
                throw new UserError("本机音色请填写服务已保存的参考 ID。");
        }
        return voice;
    }
    internal sealed class Entry {
        internal string Id,Title;
    }
    internal sealed class Page {
        internal readonly List<Entry> Items=new List<Entry>();
        internal bool Next;
    }
    internal static Page Parse(byte[] bytes,bool cloud,int page)
    {
        var data=new JavaScriptSerializer{RecursionLimit=32,MaxJsonLength=4194304}
            .DeserializeObject(new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF'));
        var rows=(Provider.Get(data,cloud?"items":"reference_ids")??Provider.Get(data,"voices")??
            Provider.Get(data,"data")??data) as object[];
        if(rows==null || Object.Equals(Provider.Get(data,"success"),false))
            throw new UserError("无法读取音色列表，可直接填写音色 ID。");
        int total;
        var result=new Page();
        result.Next=cloud && rows.Length>0 && Int32.TryParse(Convert.ToString(Provider.Get(data,"total")),out total) && total>page*100;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in rows){
            string id=row as string ?? Provider.Get(row,"_id") as string ?? Provider.Get(row,"id") as string ??
                Provider.Get(row,"voice_id") as string ?? Provider.Get(row,"voice") as string;
            if(String.IsNullOrWhiteSpace(id) || id.Length>255 || Regex.IsMatch(id,@"[\p{C}/\\:]") || !seen.Add(id))continue;
            string title=(Provider.Get(row,"title")??Provider.Get(row,"name")) as string;
            if(String.IsNullOrWhiteSpace(title))title=id;
            title=Regex.Replace(title,@"[\p{C}]"," ").Trim();
            result.Items.Add(new Entry{Id=id,Title=title.Length>42?title.Substring(0,42)+"…":title});
        }
        return result;
    }
}

internal static partial class Provider
{
    internal static Task<FishService.Page> FishVoices(Settings settings,bool localService,int page,CancellationToken cancel,HttpClient transport=null)
    {
        var endpoint=FishService.Endpoint(settings,localService);
        if(endpoint.AbsolutePath=="/generate")throw new UserError("请选择本机 .s2voice 文件或填写音色名。");
        string path=!localService?"/model?self=true&page_size=100&page_number="+page:
            endpoint.AbsolutePath=="/v1/audio/speech"?"/v1/audio/voices":"/v1/references/list";
        return Send(HttpMethod.Get,new Uri(endpoint,path),localService?settings.FishLocalKey:settings.FishKey,
            null,cancel,"Fish 音色",new ApiLimits(12000,12000,10000,25000),async(stream,type,request)=>{
                var bytes=await ReadBytes(stream,4194304,request).ConfigureAwait(false);
                return FishService.Parse(bytes,!localService,page);
            },transport);
    }
    private static Task<byte[]> FishSpeak(Settings settings,string text,CancellationToken cancel,HttpClient transport)
    {
        bool localService=settings.FishLocal;
        var endpoint=FishService.Endpoint(settings,localService);
        string id=FishService.Voice(settings);
        HttpContent body;
        if(!localService){
            body=Json(new {text=text,reference_id=id,format="wav",latency="balanced"});
        }else if(endpoint.AbsolutePath=="/generate"){
            var form=new MultipartFormDataContent();
            form.Add(new StringContent(text,Encoding.UTF8),"\"text\"");
            form.Add(new StringContent(id,Encoding.UTF8),"\"voice\"");
            body=form;
        }else if(endpoint.AbsolutePath=="/v1/audio/speech"){
            body=Json(new {input=text,model="s2-pro",voice=id,response_format="wav"});
        }else{
            body=Json(new {text=text,reference_id=id,format="wav",streaming=false,use_memory_cache="on"});
        }
        return Send(HttpMethod.Post,endpoint,localService?settings.FishLocalKey:settings.FishKey,body,cancel,
            localService?"Fish 本机":"Fish Audio",ApiLimits.Speech,ReadSpeech,transport,!localService);
    }
}
