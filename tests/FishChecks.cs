using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class FishChecks
{
    private static void Check(bool ok,string label) {
        if(!ok)throw new Exception("FAIL Fish "+label);
        Console.WriteLine("PASS Fish "+label);
    }
    private sealed class Cloud : HttpMessageHandler {
        internal byte[] Clip;
        internal int Posts;
        internal bool Good=true,Deny;
        internal readonly List<string> Ids=new List<string>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage m,CancellationToken token){
            Good&=m.RequestUri.GetLeftPart(UriPartial.Authority)=="https://api.fish.audio" &&
                m.Headers.Authorization.ToString()=="Bearer cloud-only";
            if(m.Method==HttpMethod.Get){
                Good&=m.RequestUri.AbsolutePath=="/model" && m.RequestUri.Query.Contains("self=true") && !m.Headers.Contains("model");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(
                    "{\"total\":1,\"items\":[{\"_id\":\"anby-only\",\"type\":\"tts\",\"title\":\"安比\"}]}",
                    Encoding.UTF8,"application/json")};
            }
            Posts++;
            string raw=await m.Content.ReadAsStringAsync();
            var body=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(raw);
            Good&=m.RequestUri.AbsolutePath=="/v1/tts" && m.Headers.GetValues("model").Single()=="s2-pro" &&
                m.Content.Headers.ContentType.MediaType=="application/json" &&
                (string)body["text"]=="你好。" && (string)body["format"]=="wav" &&
                !body.ContainsKey("model") && !body.ContainsKey("references") && !raw.Contains("secret") && !raw.Contains("私人");
            Ids.Add((string)body["reference_id"]);
            return Deny?new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent("sensitive")}:
                new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(Clip)};
        }
    }
    internal static async Task Run(string root,byte[] wav){
        var ct=CancellationToken.None;
        var s=new Settings{Mode=OutputMode.Fish,FishKey="cloud-only",FishVoice="https://fish.audio/m/fairy-id/",
            FishServer=root,FishLocalKey="local-only",FishLocalVoice="studio",SpeechKey="secret",ChatKey="secret"};
        var a=s.Contacts[0];a.Live=true;a.Voice="fish-cloud";a.FishVoice="anby-only";a.Transcript="私人";
        var b=s.Contacts[1];b.Live=true;b.Voice="fish-local";b.FishLocalVoice="nicole-local";
        var http=new Cloud{Clip=wav};
        using(var client=new HttpClient(http)){
            var voices=await Provider.FishVoices(s,false,1,ct,client);
            Check(voices.Items.Count==1 && voices.Items[0].Id=="anby-only" && voices.Items[0].Title=="安比","cloud list");
            foreach(var profile in new[]{s,a.Profile(s),s})
                Check(wav.SequenceEqual(await Provider.Speak(profile,"你好。",ct,client)),"cloud WAV");
            Check(http.Good && String.Join(",",http.Ids)=="fairy-id,anby-only,fairy-id","model header, per-contact voice, no local data");
            http.Deny=true;bool denied=false;
            try{await Provider.Speak(s,"你好。",ct,client);}catch(UserError e){denied=e.Message.Contains("401")&&!e.Message.Contains("sensitive");}
            Check(denied && http.Posts==4,"no replay or fallback after auth failure");
            a.FishVoice="";
            bool missing=false;
            try{await Provider.Speak(a.Profile(s),"你好。",ct,client);}catch(UserError){missing=true;}
            Check(missing && http.Posts==4,"no fallback to Fairy for missing contact ID");
        }
        var list=await Provider.FishVoices(s,true,1,ct);
        Check(list.Items.Count==2 && list.Items[1].Id=="nicole-local","local voice list");
        Check(wav.SequenceEqual(await Provider.Speak(b.Profile(s),"联系人",ct)) && !s.FishLocal,"local contact leaves cloud Fairy unchanged");
        s.FishLocal=true;
        foreach(var route in new[]{"","/v1","/v1/tts","/generate","/v1/audio/speech"}){
            s.FishServer=root+route;
            Check(wav.SequenceEqual(await Provider.Speak(s,"本机试听",ct)),"local endpoint "+route);
        }
        foreach(string invalid in new[]{"https://api.fish.audio/v1/tts","http://127.0.0.1@example.org","http://localhost:123/tts?key=a","file:///D:/example"}){
            s.FishServer=invalid;bool rejected=false;
            try{s.ValidateSpeech();}catch(UserError){rejected=true;}
            Check(rejected,"invalid local URL rejected");
        }
        s.FishServer=root;
        using(var source=new CancellationTokenSource(180)){
            bool stopped=false;
            try{await Provider.Speak(s,"取消",source.Token);}catch(OperationCanceledException){stopped=true;}
            Check(stopped,"abort stalled audio");
        }
        bool invalidAudio=false;
        try{await Provider.Speak(s,"错误",ct);}catch(UserError e){invalidAudio=!e.Message.Contains("sensitive");}
        Check(invalidAudio,"reject JSON response");
        var spoken=new List<string>();SpeechQueue queue=null;
        using(queue=new SpeechQueue(s,ct,(clip,token,progress)=>{
            progress(clip.Frames);spoken.Add(queue.Current.Text);
        })){
            queue.Feed("第一句。第二句。");queue.Finish();await queue.Completion;
            Check(queue.Error==null && String.Join("",spoken)=="第一句。第二句。" &&
                queue.Current.From==4 && queue.Current.Finished,"playback and caption positions");
        }
    }
}
