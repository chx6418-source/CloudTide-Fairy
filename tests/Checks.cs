using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class Checks
{
    private static void Verify(bool ok, string what) {
        if (!ok) throw new Exception("FAIL " + what);
        Console.WriteLine("PASS " + what);
    }
    private static async Task Reject(Func<Task> run,string label,params string[] expected){
        try {await run();throw new Exception("Unexpected success "+label);}
        catch(UserError e){
            Verify(!e.Message.Contains("sensitive") && expected.All(t=>e.Message.Contains(t)),label+" "+e.Message);
        }
    }
    // A loopback fixture closes during negotiation. No certificate is trusted,
    // no credentials are read and no HTTP payload can reach the listener.
    private static async Task CheckTlsStart() {
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        try {
            var peer=new Settings {ChatUrl="https://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port,Model="local-test"};
            using(var timeout=new CancellationTokenSource(5000)){
                var accepting=listener.AcceptTcpClientAsync();
                var call=Provider.Chat(peer,new Turn[0],"test",part=>{},timeout.Token);
                int received=0;
                if(await Task.WhenAny(accepting,call)==accepting){
                    using(var socket=await accepting){
                        var read=socket.GetStream().ReadAsync(new byte[1],0,1);
                        if(await Task.WhenAny(read,Task.Delay(3000))==read) {
                            try { received=await read; } catch(IOException) {}
                        }
                    }
                }
                try { await call; throw new Exception("Unexpected HTTPS response"); }
                catch(UserError){}catch(OperationCanceledException){}
                Verify(received>0,"provider starts HTTPS with Windows system TLS defaults");
            }
        } finally { listener.Stop(); }
    }
    private static void CheckLoginShortcut(string dir) {
        // Exercise Windows' real .lnk format outside either user's Startup folder.
        string folder=Path.Combine(dir,"启动 测试");
        string file=Path.Combine(folder,"CloudTide Fairy.lnk");
        var entry=new LoginShortcut(folder);
        try {
            Verify(!entry.Enabled,"no login entry in an empty profile");
            entry.Enable();
            entry.Enable();
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            dynamic link=shell.CreateShortcut(file);
            try {
                Verify(entry.Enabled && Directory.GetFiles(folder).Length==1 &&
                    String.Equals((string)link.TargetPath,Path.Combine(SettingsStore.Root,"CloudTide.FairyInput.exe"),StringComparison.OrdinalIgnoreCase) &&
                    (string)link.Arguments=="--startup" &&
                    String.Equals((string)link.WorkingDirectory,SettingsStore.Root,StringComparison.OrdinalIgnoreCase),
                    "one standard Windows shortcut launches the installed Fairy in tray mode");
                entry.Disable();
                Verify(!File.Exists(file) && !entry.Enabled,"disabling sign-in removes the owned shortcut");
                link.Arguments="--other";
                link.Save();
                var before=File.ReadAllBytes(file);
                Verify(!entry.Enabled,"a different command is not a Fairy startup registration");
                bool refused=false;
                try {entry.Enable();} catch(UserError){refused=true;}
                entry.Disable();
                Verify(refused && File.ReadAllBytes(file).SequenceEqual(before),"never replace or delete another startup command");
            } finally {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        } finally {
            if(File.Exists(file))File.Delete(file);
            if(Directory.Exists(folder))Directory.Delete(folder);
        }
    }
    private static async Task Check(string url, string dir) {
        CheckLoginShortcut(dir);
        ServicePointManager.SecurityProtocol=SecurityProtocolType.SystemDefault;
        await CheckTlsStart();
        var s = new Settings { ChatUrl=url+"/v1", ChatKey="model-test", Model="dialog",
            SpeechUrl=url+"/v1/audio/speech", SpeechKey="voice-test", SpeechModel="speech", SpeechVoice="a",
            AsrUrl=url+"/v1", AsrKey="input-test", AsrModel="write", UseMicrophone=true, Captions=true,
            LocalUrl=url+"/tts", Mode=OutputMode.Compatible };
        var store = new SettingsStore(dir);
        await CheckReasoning(store);
        CheckDialogueStyle(store);
        await CheckUsage();
        CheckContext(store,s);
        CheckRetention(store);
        CheckFishSettings(store);
        CheckPersonal(store,s);
        await CheckMemoryTools(store,s);
        store.Save(s);
        store.Save(s);
        var raw = File.ReadAllBytes(Path.Combine(dir,"services.dat"));
        var copy = store.Load();
        Verify(!Encoding.UTF8.GetString(raw).Contains("voice-test") && copy.Captions && copy.UseMicrophone
            && copy.ChatKey == s.ChatKey && copy.Mode == s.Mode && copy.Persona == s.Persona,
            "DPAPI save, atomic update and reload");
        store.Forget();
        Verify(store.Load().ChatKey == "", "forget");
        var localVoice = new Settings { Mode=OutputMode.CosyVoice3, CosyVoiceRoot=dir };
        store.Save(localVoice);
        var restored = store.Load();
        Verify(restored.Mode==OutputMode.CosyVoice3 && restored.CosyVoiceRoot==dir &&
            (int)OutputMode.Local==2 && (int)OutputMode.Silent==3, "CosyVoice3 profile and legacy voice modes");
        Verify(!restored.PrewarmCosyOnStartup && restored.PrewarmCosy && !restored.KeepCosyReady,
            "new profile wakes on demand and stays cold at login");
        SettingsStore.WriteProtected(Path.Combine(dir,"services.dat"),new{PrewarmCosy=true,KeepCosyReady=true});
        var upgraded=store.Load();
        Verify(!upgraded.PrewarmCosyOnStartup && upgraded.PrewarmCosy && upgraded.KeepCosyReady,
            "old warmup and keep-ready flags do not opt into login warmup");
        foreach(bool login in new[]{false,true})foreach(bool wake in new[]{false,true}){
            store.Save(new Settings{PrewarmCosyOnStartup=login,PrewarmCosy=wake});
            var saved=store.Load();
            Verify(saved.PrewarmCosyOnStartup==login && saved.PrewarmCosy==wake,
                "encrypted warmup preferences survive reload, login="+login+", wake="+wake);
        }
        store.Save(restored);
        foreach (var invalid in new[]{"", "relative", @"\\server\share", "https://example.org"}) {
            localVoice.CosyVoiceRoot=invalid;
            try { localVoice.ValidateSpeech(); throw new Exception("Non-local voice directory"); } catch(UserError) {}
        }
        using (var q=new SpeechQueue(restored,CancellationToken.None,(w,t,progress)=>{})) {
            q.Feed("本地。"); q.Finish(); await q.Completion;
            Verify(q.Error!=null && q.Error.Contains(".venv"),"no HTTP fallback when the local installation is missing");
        }
        store.Forget();
        Verify(Settings.Endpoint("https://example.org",Settings.ChatPath).AbsolutePath == "/v1/chat/completions"
            && Settings.Endpoint(url+"/edge/chat/completions/", Settings.ChatPath).AbsolutePath == "/edge/chat/completions", "URLs");
        var deepseek = new Settings { ChatUrl="https://api.deepseek.com", Model="DeepSeek-V4.1-Flash" };
        deepseek.ValidateChat();
        Verify(deepseek.Model=="deepseek-flash" &&
            Settings.Endpoint(deepseek.ChatUrl,Settings.ChatPath).AbsoluteUri=="https://api.deepseek.com/chat/completions",
            "DeepSeek official V4.1 Flash model ID and chat endpoint");
        var other = new Settings {ChatUrl="https://example.org/v1", Model="DeepSeek-V4.1-Flash"};
        other.ValidateChat();
        Verify(other.Model=="DeepSeek-V4.1-Flash" &&
            Settings.Endpoint("https://api.deepseek.com/v1",Settings.ChatPath).AbsolutePath=="/v1/chat/completions",
            "other providers keep their IDs and explicit API versions survive");
        foreach (string item in new[]{"http://example.org","https://example.org?a=1","https://user@example.org","https://example.org/#key"}) {
            try { Settings.Endpoint(item,Settings.ChatPath); throw new Exception("URL accepted"); } catch(UserError) {}
        }
        try { Settings.Endpoint("https://example.org",""); throw new Exception("Bad local URL"); } catch(UserError) {}
        var token = CancellationToken.None;
        var chinese = Audio.Voices().FirstOrDefault();
        var clip = Audio.Synthesize(chinese,"你好，这是一段来自本机的中文语音试听。",token);
        Audio.CheckWave(clip);
        Verify(clip.Length > 16000 && clip.Skip(128).Any(x=>x>10), "Windows synthesis "+chinese+" "+clip.Length+" bytes");
        File.WriteAllBytes(Path.Combine(dir,"voice.wav"),clip);
        await FishChecks.Run(url,clip);
        await CheckStreamedQuotes(url);
        var pieces = new List<string>();
        var turns = new List<Turn>();
        var spoken = new List<string>();
        SpeechQueue queue=null;
        using (queue = new SpeechQueue(s,token,(data,cancel,progress)=>{
            Audio.CheckWave(data.Data);
            progress(data.Frames);
            spoken.Add(queue.Current.Text);
        })) {
            var chat = Provider.Chat(s,turns,"测试",value=>{lock(pieces) pieces.Add(value);queue.Feed(value);},token);
            var start = DateTime.UtcNow;
            while (!chat.IsCompleted && (DateTime.UtcNow-start).TotalSeconds<5) {
                lock(pieces) if(pieces.Count>0) break;
                await Task.Delay(10);
            }
            Verify(!chat.IsCompleted,"streaming before response ends");
            string reply = await chat;
            Verify(reply == "第一句。第二句！" && pieces.Count==3, "UTF-8 SSE, role/usage packets and [DONE]");
            turns.Add(new Turn("测试",reply));
            queue.Finish(); await queue.Completion;
            Verify(queue.Error == null && String.Join("|",spoken) == "第一句。|第二句！","ordered per-sentence speech");
        }
        Verify(await Provider.Chat(s,turns,"下文",part=>{},token) == "收到", "JSON fallback with previous turn");
          var displays=new StringBuilder();
          var faceChanges=new List<string>();
          Action<string> onMark=name=>faceChanges.Add(name+"@"+displays.Length);
          var marked=await Provider.Chat(s,turns,"表情回传",part=>displays.Append(part),token,expression:onMark);
          Verify(marked=="第一句。第二句！" && displays.ToString()==marked &&
              String.Join("|",faceChanges)=="gentle@0|joy@4","split expression markers are separated from streaming text and history");
          await Reject(()=>Provider.Chat(s,turns,"仅表情",part=>{},token,expression:onMark),"empty expression-only reply");
          string fixture="[[eye:warm]]好💙。[[EYE: calm ]]看[链接](url)和[[列表]]。[[eye:unknown_1]]结尾[";
          for(int cut=0;cut<=fixture.Length;cut++){
              displays.Clear();faceChanges.Clear();
              var filter=new ExpressionStream(part=>displays.Append(part),onMark);
              filter.Feed(fixture.Substring(0,cut));filter.Feed(fixture.Substring(cut));filter.Finish();
              if(displays.ToString()!="好💙。看[链接](url)和[[列表]]。结尾[" || String.Join("|",faceChanges)!="warm@0|calm@4")
                  throw new Exception("expression chunk boundary "+cut);
          }
          Verify(true,"all expression splits, unknown cues, UTF-16 and Markdown");
        s.Mode = OutputMode.Local;
        var wave = await Provider.Speak(s,"本地", token);
        Audio.CheckWave(wave);
        Verify(wave.Length == clip.Length, "loopback custom JSON TTS");
        var packed = Microphone.Pack(new byte[32000]);
        Audio.CheckWave(packed);
        Verify(await Provider.Transcribe(s,packed,token)=="识别结果", "synthetic microphone WAV and multipart ASR");
        foreach(var question in new[]{"aborted","insufficient_system_resource","tool_calls","报错事件","残缺编码"}){
            await Reject(()=>Provider.Chat(s,turns,question,part=>{},token),"partial answer rejected "+question);
        }
        foreach(var q in new[]{"错标JSON","错标SSE","分行"})
            Verify(await Provider.Chat(s,turns,q,part=>{},token)=="就绪","JSON/SSE compatibility "+q);
        await Reject(()=>Provider.Chat(s,turns,"错误页面",p=>{},token),"wrong endpoint","网页");
        await Reject(()=>Provider.Chat(s,turns,"余额",p=>{},token),"balance","402","余额");
        await Reject(()=>Provider.Chat(s,turns,"超长",p=>{},token),"body too large","413","缩短");
        s.Mode=OutputMode.Compatible;
        await Reject(()=>Provider.Speak(s,"故障",token),"TTS JSON error","朗读");
        await Reject(async()=>{Audio.CheckWave(await Provider.Speak(s,"截断",token));},"truncated TTS","不完整");
        s.AsrModel="write-fail";
        await Reject(()=>Provider.Transcribe(s,packed,token),"ASR status","转写","504");
        s.AsrModel="write";
        await Reject(()=>Provider.Chat(s,turns,"限制",p=>{},token),"model cooldown","429","2 秒");
        await Reject(()=>Provider.Chat(s,turns,"限制",p=>{},token),"early retry blocked in process","秒");
        Verify(await Provider.Transcribe(s,packed,token)=="识别结果","chat cooldown does not block ASR");
        await Reject(()=>Provider.Speak(s,"限流",token),"speech cooldown","朗读","429");
        await Task.Delay(2110);
        Verify(await Provider.Chat(s,turns,"限制",p=>{},token)=="就绪","manual recovery after cooldown");
        await Reject(()=>Provider.Chat(s,turns,"繁忙",p=>{},token),"server busy","503","繁忙");
        await Task.Delay(1120);
        s.Mode=OutputMode.Local;
        var shortLimit=new ApiLimits(600,650,525,2400);
        using(var guard=new CancellationTokenSource(11000)){
            foreach(var item in new[]{new[]{"连不上","响应超时"},new[]{"空心跳","首段"},new[]{"停顿","停顿"},new[]{"一直输出","总时限"}}){
                await Reject(()=>Provider.Chat(s,turns,item[0],p=>{},guard.Token,limits:shortLimit),item[0],item[1]);
            }
            Verify(await Provider.Chat(s,turns,"慢流",p=>{},guard.Token,limits:shortLimit)=="小小小小小小小小","active streams renew inactivity timer");
            Verify(await Provider.Chat(s,turns,"恢复",p=>{},guard.Token)=="就绪","recovery immediately after stalled streams");
        }
        foreach(var question in new[]{"错误","空","断流","跳转"}) {
            try { await Provider.Chat(s,turns,question,part=>{},token); throw new Exception("Unexpected success"); }
            catch(UserError e) { Verify(!e.Message.Contains("sensitive"),"safe failure "+question); }
        }
        using(var cancel = new CancellationTokenSource(500)) {
            var waiting = Provider.Chat(s,turns,"等待",part=>{},cancel.Token);
            Verify(await Task.WhenAny(waiting,Task.Delay(3500))==waiting,"abort stalled SSE");
            try { await waiting; throw new Exception("Unexpected success"); } catch (OperationCanceledException) {}
        }
        using(var guard=new CancellationTokenSource(10000)){
            for(int i=0;i<10;i++){
                var calls=Enumerable.Range(0,4).Select(n=>Provider.Chat(s,turns,n%2==0?"恢复":"错标SSE",p=>{},guard.Token));
                if(!(await Task.WhenAll(calls)).All(item=>item=="就绪"))throw new Exception("mixed response");
            }
        }
        Verify(true,"40 interleaved JSON and streaming replies across 10 batches after cancellations");
        await Reject(()=>Provider.Chat(s,turns,"限额",p=>{},token),"limit without Retry-After","429");
        using(var started = new ManualResetEventSlim())
        using(queue = new SpeechQueue(s,token,(data,ct,progress)=>{ started.Set(); ct.WaitHandle.WaitOne(); ct.ThrowIfCancellationRequested(); })) {
            queue.Feed("本地。不要播放。");
            queue.Finish();
            if (!started.Wait(3000)) throw new Exception("Speech stalled");
            queue.Stop();
            Verify(await Task.WhenAny(queue.Completion,Task.Delay(2000))==queue.Completion && queue.Error==null,"stop current and discard pending speech");
        }
        try { Audio.CheckWave(new byte[100]); throw new Exception("Invalid audio"); } catch(UserError) {}
        Verify(true,"invalid WAV rejected");
        var cues=new List<SpeechCue>();
        using(queue=new SpeechQueue(s,token,(data,ct,advance)=>{
            var prior=queue.Current;
            advance(0);
            Verify(queue.Current==prior,"prepared audio cannot publish a premature subtitle");
            advance(data.Frames/2);
            var cue=queue.Current;
            Verify(cue!=null && cue!=prior && !cue.Finished && cue.Ratio>0 && cue.Ratio<1,"device progress arrives during playback");
            cues.Add(cue);
            advance(data.Frames);
        })) {
            queue.Feed(" \r\n  本");queue.Feed("地。\n 本地。");
            queue.Finish();await queue.Completion;
            Verify(queue.Error==null && cues.Count==2 && cues[0].From==5 && cues[1].From==10 &&
                cues[1].Id==2 && cues[1].To==13 && cues[0].Finished && cues[1].Ratio==1,"repeated streamed phrases retain exact offsets");
        }
        var pulses=new byte[32000];
        for(int i=8000;i<14400;i+=2)pulses[i+1]=15;
        for(int i=22400;i<30500;i+=2)pulses[i+1]=15;
        var sample=Audio.CheckWave(Microphone.Pack(pulses));
        var timing=new SpeechCue(1,0,"停顿。",sample);
        Verify(!timing.Advance(2000) && timing.Advance(7150),"ignore leading silence");
        double ratio=timing.Ratio;
        timing.Advance(11100);
        Verify(timing.Ratio-ratio<.08,"pauses slow the caption cursor");
        // A real device with silent samples. Exercise frame progress and cancellation.
        var silence=Audio.CheckWave(Microphone.Pack(new byte[12800]));
        var positions=new List<int>();
        Playback.Play(silence,token,positions.Add);
        Verify(positions.Any(i=>i>0 && i<silence.Frames) && positions.Last()==silence.Frames,"output device reports intermediate and final frames");
        using(var cancel=new CancellationTokenSource(90)) {
            try {Playback.Play(silence,cancel.Token,i=>{});throw new Exception("Audio ignored cancellation");}
            catch(OperationCanceledException){}
        }
        Verify(true,"stop an in-flight PCM buffer");
    }
    private static async Task CheckReasoning(SettingsStore store)
    {
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var config=new Settings {ChatUrl="https://api.deepseek.com",Model="deepseek-flash"};
        Func<string,Settings> choose=value=>{
            var map=json.Deserialize<Dictionary<string,object>>(json.Serialize(config));
            map["ReasoningEffort"]=value;
            return json.Deserialize<Settings>(json.Serialize(map));
        };
        var history=new[]{new Turn("第一句","第一答")};
        var plan=WebSearch.Plan(config,"你好",false);
        var original=Provider.ChatBody(config,history,"你好",plan,"");
        Verify(!original.ContainsKey("reasoning_effort") && json.Serialize(original).Contains("\"type\":\"disabled\"") &&
            !Provider.ChatBody(config,history,"你好",null,"").ContainsKey("thinking"),"auto retains previous DeepSeek tools and plain modes");
        foreach(string level in new[]{"low","high","max","none"}){
            var profile=choose(level);
            store.Save(profile);
            var loaded=store.Load();
            foreach(var task in new[]{plan,null,WebSearch.Plan(config,"阅读 https://example.org/news",true)}){
                var body=Provider.ChatBody(loaded,history,"你好",task,"");
                var encoded=json.DeserializeObject(json.Serialize(body));
                bool off=level=="none";
                Verify((string)Provider.Get(Provider.Get(encoded,"thinking"),"type")== (off?"disabled":"enabled") &&
                    (off?!body.ContainsKey("reasoning_effort"):(string)Provider.Get(body,"reasoning_effort")==level) &&
                    MemoryBook.Profile(loaded)==MemoryBook.Profile(config),"DeepSeek selected effort across encrypted restart and chat, search and URL tools "+level);
            }
        }
        var invalid=choose("unsupported");
        try{Provider.ChatBody(invalid,history,"测试",null,"");throw new Exception("invalid effort sent");}
        catch(UserError){Verify(true,"invalid effort rejected before sending");}
        var autoDefault=choose("");
        autoDefault.ChatUrl="https://example.org/v1";
        Verify(!Provider.ChatBody(autoDefault,history,"你好",null,"").ContainsKey("reasoning_effort"),"compatible default omits optional field");
        foreach(var level in new[]{"none","minimal","low","medium","high","xhigh","max"}){
            var compatible=choose(level);compatible.ChatUrl="https://example.org/v1";
            var output=Provider.ChatBody(compatible,history,"你好",null,"",new MemoryTools(new MemoryBook(store,compatible),"你好"));
            Verify(!output.ContainsKey("thinking") && (string)Provider.Get(output,"reasoning_effort")==level,
                "compatible effort without provider-specific fields "+level);
        }
        var deep=choose("low");
        var web=WebSearch.Plan(deep,"游戏活动",false);
        var recent=new MemoryBook(store,deep);
        recent.RememberRound("问题","答复","fixture-only");
        var resumed=new MemoryBook(store,deep);
        Verify(json.Serialize(Provider.ChatBody(deep,recent.History(),"继续",web,"")).Contains("fixture-only") &&
            !json.Serialize(Provider.ChatBody(deep,recent.History(),"继续",null,"")).Contains("fixture-only") &&
            !json.Serialize(Provider.ChatBody(choose("none"),recent.History(),"继续",web,"")).Contains("fixture-only") &&
            resumed.History()[0].Continuation==null && resumed.History()[0].Answer=="答复" &&
            !json.Serialize(new MemoryBook.Round{continuation="fixture-only"}).Contains("fixture-only"),
            "temporary tool metadata stays in process for the same model only and is excluded from the encrypted notebook");
        recent.ClearRecent();
        var search=new SearchFixture{web=web,scenario="follow-stream"};
        using(var http=new System.Net.Http.HttpClient(search)){
            await Provider.Chat(deep,history,"游戏活动",p=>{},CancellationToken.None,web,"private-note",null,http);
            Verify(search.bodies.Count==3 && search.bodies[0].Contains("\"reasoning_effort\":\"low\"") &&
                !search.bodies[1].Contains("reasoning") && !search.bodies[2].Contains("private-note") &&
                search.bodies[2].Contains("\"reasoning_effort\":\"low\""),"search decision and summary share effort, search endpoint never receives it");
        }
        const string input="我的代号是青瓷。请把这条信息写进长期记忆里。";
        var fake=new NotebookFixture{scenario="reasoning",content="我的代号是青瓷"};
        var book=new MemoryBook(store,deep);
        using(var http=new System.Net.Http.HttpClient(fake)){
            var visible=new StringBuilder();
            string reply=await Provider.Chat(deep,history,input,p=>visible.Append(p),CancellationToken.None,
                transport:http,memory:new MemoryTools(book,input));
            Verify(fake.requests==2 && fake.replayed && fake.offered && !reply.Contains("fixture-only") &&
                !visible.ToString().Contains("fixture-only") && book.Notes=="我的代号是青瓷","tool continuation echoes only same-call metadata to provider, never to speech, notes or captions");
        }
        MemoryBook.ForgetProfiles(store);store.Forget();
    }
    private sealed class NotebookFixture:System.Net.Http.HttpMessageHandler
    {
        internal int requests;
        internal string scenario,content;
        internal bool offered,replayed;
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage message,CancellationToken ct)
        {
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            string body=await message.Content.ReadAsStringAsync();
            if(++requests==1)offered=body.Contains("\"name\":\"write_memory\"") && body.Contains("\"name\":\"read_memory\"");
            if(requests==2 && scenario=="reasoning"){
                var obj=json.DeserializeObject(body);
                var list=(object[])Provider.Get(obj,"messages");
                replayed=(string)Provider.Get(list[list.Length-2],"reasoning_content")=="fixture-only" &&
                    (string)Provider.Get(obj,"reasoning_effort")=="low" && Provider.Get(obj,"tools")==null;
            }
            if(requests==2 && scenario=="ack-error")return new System.Net.Http.HttpResponseMessage(HttpStatusCode.InternalServerError);
            string data;
            if(scenario=="no-call" || scenario=="disabled" || requests>1)
                data=json.Serialize(new{choices=new[]{new{message=new{content="已经记住了。"},finish_reason="stop"}}});
            else{
                Func<string,string,string,object> call=(id,name,arguments)=>new{id=id,type="function",function=new{name=name,arguments=arguments}};
                var first=call("call_01","write_memory",scenario=="broken"?"{":json.Serialize(new{content=content}));
                var calls=scenario=="mixed"?new[]{first,call("call_02","search_web","{}")}:
                    scenario=="parallel"?new[]{first,call("call_02","write_memory","{}")}:new[]{first};
                data=json.Serialize(new{choices=new[]{new{message=new{tool_calls=calls},finish_reason=scenario=="partial"?"stop":"tool_calls"}}});
                if(scenario=="reasoning")data="data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"fixture-\"}}]}\n\n"+
                    "data: "+json.Serialize(new{choices=new[]{new{delta=new{reasoning_content="only",tool_calls=calls},finish_reason="tool_calls"}}})+"\n\ndata: [DONE]\n\n";
            }
            return new System.Net.Http.HttpResponseMessage(HttpStatusCode.OK){
                Content=new System.Net.Http.StringContent(data,Encoding.UTF8,"application/json")};
        }
    }
    private static async Task CheckMemoryTools(SettingsStore store,Settings s)
    {
        const string question="我的代号是青瓷。请把这条信息写进长期记忆里。";
        const string fact="我的代号是青瓷";
        var book=new MemoryBook(store,s);
        foreach(string scenario in new[]{"unrequested","quoted","negative","invented","previous-denied","broken","mixed","parallel","partial","stale","no-call","disabled","ack-error"}){
            string input=scenario=="unrequested"?fact:scenario=="quoted"?"请解释「把我的代号是青瓷写入长期记忆」":
                scenario=="negative"?"我的代号是青瓷，不要存进长期记忆。":question;
            var fake=new NotebookFixture{scenario=scenario,content=scenario=="invented"?"未经确认的内容":scenario=="previous-denied"?"$previous":fact};
            s.UseMemoryTools=scenario!="disabled";
            var access=new MemoryTools(book,input,current:()=>scenario!="stale");
            var pieces=new StringBuilder();
            string answer=null;
            using(var http=new System.Net.Http.HttpClient(fake)){
                try{
                    answer=await Provider.Chat(s,new Turn[0],input,p=>pieces.Append(p),CancellationToken.None,transport:http,memory:access);
                }catch(UserError){}
            }
            var loaded=new MemoryBook(store,s);
            bool ok;
            if(scenario=="ack-error")ok=fake.requests==2 && loaded.Notes==fact && answer.Contains("已写入") && access.Receipt!=null;
            else{
                ok=fake.requests==1 && loaded.NoteCount==0 && access.Receipt==null;
                if(scenario=="no-call")ok&=answer.Contains("没有保存") && !pieces.ToString().Contains("已经记住");
                else if(scenario!="disabled")ok&=answer==null && pieces.Length==0;
            }
            Verify(ok && fake.offered==s.UseMemoryTools,"model memory tool "+scenario);
        }
        book.RememberRound("我喜欢淡茶。","不要保存助手的回答");
        var prior=new MemoryTools(book,"请将我上一句说的内容放进长期记忆，明天也要记得。");
        prior.Accept("t1","write_memory","{\"content\":\"$previous\"}");
        using(var stopped=new CancellationTokenSource()){
            stopped.Cancel();
            try{await prior.Execute(stopped.Token);throw new Exception("cancelled memory action");}catch(OperationCanceledException){}
        }
        Verify(book.NoteCount==1,"cancelled memory tool never writes");
        await prior.Execute(CancellationToken.None);
        Verify(book.ReadNotes().SequenceEqual(new[]{fact,"我喜欢淡茶。"}),"model memory tool resolves only the prior user voice");
        MemoryBook.ForgetProfiles(store);
    }
    private static async Task CheckUsage() {
        var totals=new PromptUsage();
        const string last="{\"choices\":[{\"delta\":{\"content\":\"收到\"},\"finish_reason\":\"stop\"}],\"usage\":";
        const string hit="{\"prompt_tokens\":120,\"prompt_cache_hit_tokens\":80,\"prompt_cache_miss_tokens\":40}";
        const string next="{\"prompt_tokens\":80,\"prompt_tokens_details\":{\"cached_tokens\":20}}";
        const string tail="{\"choices\":[],\"usage\":"+next+"}";
        foreach(var payload in new[]{
            "data: "+last+hit+"}\n\ndata: [DONE]\n\n",
            "data: "+last+"null}\n\ndata: "+tail+"\n\ndata: "+tail+"\n\ndata: [DONE]\n\n",
            last+"{\"prompt_cache_hit_tokens\":0,\"prompt_cache_miss_tokens\":50}}",
            last+"{\"prompt_tokens\":3,\"prompt_cache_hit_tokens\":4}}",
            last+"{\"prompt_tokens\":40,\"prompt_cache_hit_tokens\":\"\"}}",
            last+"{\"prompt_tokens\":40}}", last+"null}"}){
            using(var request=new ApiRequest("对话",new Uri("http://127.0.0.1/"),"",ApiLimits.Chat,CancellationToken.None)){
                request.ReceivedHeaders();
                string response=await Provider.ReadReply(new MemoryStream(Encoding.UTF8.GetBytes(payload)),x=>{},request,null,null,totals);
                Verify(response=="收到","usage never changes streamed text");
            }
        }
        Verify(totals.Requests==3 && totals.Hits==100 && totals.Input==250 && totals.Percent=="40.0%",
            "token-weighted prefix usage, repeated final events, zero hits and unsupported fields");
    }
    private static void CheckContext(SettingsStore store,Settings s) {
        var book=new MemoryBook(store,s);
        for(int i=1;i<=7;i++)book.RememberRound("问题"+i,"答案"+i);
        var heads=new List<string>();
        foreach(int n in new[]{4,5,6,4,5,6}){
            book=new MemoryBook(store,s);
            var slice=book.HistoryFor("下一题");
            Verify(slice.Count==n && book.History().Count==6,"cost window "+n+" after restart and six saved locally");
            heads.Add(slice[0].Question);
            if(n<6){
                book.SaveNotes("保持原来的记忆");
                Verify(book.HistoryFor("第一轮我问了什么？").Count==6 && book.HistoryFor("还记得之前的计划吗").Count==6 &&
                    book.HistoryFor("5轮前的问题").Count==6,"earlier references restore all six rounds");
                Verify(book.HistoryFor("下一题").Count==n,"unchanged after notes and retries");
            }
            book.RememberRound("问题"+(7+heads.Count),"答案"+(7+heads.Count));
        }
        Verify(String.Join(",",heads)=="问题4,问题4,问题4,问题7,问题7,问题7","same leading round for three requests");
        var profile=new Settings{ChatUrl="https://api.deepseek.com",Model="deepseek-flash",AutoWeb=true,Persona="测试角色"};
        var web=WebSearch.Plan(profile,"游戏活动",false);
        var prev=new[]{new Turn("绝区零","答复")};
        web.ResolveTopic("游戏活动",prev);
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var a=Provider.ChatBody(profile,prev,"游戏活动",web,"测试记忆");
        var b=Provider.ChatBody(profile,prev,"换个话题",WebSearch.Plan(profile,"换个话题",false),"测试记忆");
        Verify(web.Topic!="" && json.Serialize(((List<object>)a["messages"])[0])==json.Serialize(((List<object>)b["messages"])[0])
            && json.Serialize(a["tools"])==json.Serialize(b["tools"]),"short follow-up keeps the system and tool prefix");
        MemoryBook.ForgetProfiles(store);
    }
    private static void CheckFishSettings(SettingsStore store) {
        var s=new Settings{Mode=OutputMode.Fish,FishKey="fish-secret",FishVoice="fairy-id",
            FishServer="http://127.0.0.1:8080",FishLocalVoice="studio",FishLocalKey="local-secret"};
        s.Contacts[0].Voice="fish-cloud";
        s.Contacts[0].Live=true;
        s.Contacts[0].FishVoice="anby-only";
        s.Contacts[1].Voice="fish-local";
        s.Contacts[1].Live=true;
        s.Contacts[1].FishLocalVoice="nicole-local";
        store.Save(s);s=store.Load();
        var disk=Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(store.Folder,"services.dat")));
        Verify(s.Mode==OutputMode.Fish && !s.FishLocal && s.FishKey=="fish-secret" && s.FishLocalKey=="local-secret" &&
            s.FishVoice=="fairy-id" && s.FishLocalVoice=="studio" && s.Contacts[0].FishVoice=="anby-only" &&
            s.Contacts[1].FishLocalVoice=="nicole-local" && !disk.Contains("fish-secret") && !disk.Contains("local-secret"),
            "encrypted Fish cloud and local voices survive restart");
        store.Forget();
    }
    private static void CheckRetention(SettingsStore store) {
        var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
        Func<int,Settings> setup=n=>serializer.Deserialize<Settings>(
            "{\"Model\":\"length-test\",\"ChatUrl\":\"http://127.0.0.1:1\",\"RecentLimit\":"+n+"}");
        var s=setup(12);
        store.Save(s);
        var book=new MemoryBook(store,store.Load());
        book.SaveNotes("保留这一条");
        for(int i=1;i<=13;i++)book.RememberRound("问"+i,"答"+i);
        book=new MemoryBook(store,store.Load());
        Verify(!book.Failed && book.Count==12 && book.History().First().Question=="问2" &&
            book.History().Last().Answer=="答13","custom limit survives encrypted restart and rolls off only one pair");
        foreach(int want in new[]{10,11,12}){
            var slice=book.HistoryFor("继续");
            Verify(slice.Count==want && slice.First().Question=="问4" && book.HistoryFor("第十轮说了什么").Count==12 &&
                book.HistoryFor("10轮前聊了什么").Count==12,"prefix reuse and full recall with custom length "+want);
            book.RememberRound("问"+(want+4),"答"+(want+4));
        }
        var call=new MemoryBook(store,s.Contacts[0].Profile(s));
        for(int i=1;i<=14;i++)call.RememberRound("独立通话"+i,"收到");
        Verify(call.Count==12 && call.History().First().Question=="独立通话3" && call.Notes=="" &&
            new MemoryBook(store,s).History().First().Question=="问5","calls inherit the limit but not Fairy history");
        foreach(int n in new[]{-1,0,5,1025,10000}){
            bool rejected=false;
            try{store.Save(setup(n));}catch(UserError){rejected=true;}
            Verify(rejected && new MemoryBook(store,store.Load()).Count==12,"invalid limit keeps previous setting "+n);
        }
        store.Save(setup(6));
        book=new MemoryBook(store,store.Load());
        Verify(!book.Failed && book.Count==6 && book.History().First().Question=="问11" && book.Notes=="保留这一条",
            "a smaller limit reads the newest complete pairs without losing notes");
        book.RememberRound("问17","答17");
        s=setup(1024);store.Save(s);
        book=new MemoryBook(store,store.Load());
        Verify(book.Count==6 && book.History().First().Question=="问12","discarded rounds do not return on a later increase");
        var bulk=new MemoryBook.Data();
        for(int i=1;i<=1024;i++)bulk.Recent.Add(new MemoryBook.Round{question="P"+i,answer="A"+i});
        string file=Path.Combine(store.Folder,"memory-"+MemoryBook.Profile(s)+".dat");
        SettingsStore.WriteProtected(file,bulk);
        book=new MemoryBook(store,s);
        book.RememberRound("P1025","A1025");
        book=new MemoryBook(store,store.Load());
        var recalled=book.HistoryFor("回顾整个对话");
        Verify(!book.Failed && book.Count==1024 && recalled.Count==1024 &&
            recalled[0].Question=="P2" && recalled.Last().Answer=="A1025" &&
            ((List<object>)Provider.ChatBody(s,recalled,"问",null,"")["messages"]).Count==2050,
            "1024 short exchanges survive restart and reach the model in order");
        foreach(var pair in bulk.Recent)pair.answer=new String('长',4180);
        SettingsStore.WriteProtected(file,bulk);
        book=new MemoryBook(store,s);
        book.RememberRound("最新","短答");
        book=new MemoryBook(store,s);
        var history=book.HistoryFor("之前呢");
        Verify(book.Count==1024 && history.Count==16 && history.Last().Question=="最新" &&
            history.Sum(t=>t.Question.Length+t.Answer.Length)<=65536,"large notebook and bounded complete API history");
        book.ClearRecent();
        for(int i=0;i<20;i++)book.RememberRound("简短问题","简短答案",new String('x',120000));
        var fresh=book.HistoryFor("最近一次");
        Verify(fresh.Count==20 && fresh.Last().Continuation.Length==120000 &&
            fresh.Sum(t=>(t.Continuation??"").Length)<=262144,
            "many short answers cannot replay megabytes of transient thinking");
        MemoryBook.ForgetProfiles(store);store.Forget();
    }
    private static async Task CheckStreamedQuotes(string url){
        var voice=new Settings{Mode=OutputMode.Local,LocalUrl=url+"/tts"};
        const string phrase="「你直说没关系。」先慢慢说。『还好吗？！』\r\n  “真的……”先慢慢说。";
        var expected=new[]{"「你直说没关系。」","先慢慢说。","『还好吗？！』","“真的……”","先慢慢说。"};
        var received=new List<SpeechCue>();
        SpeechQueue queue=null;
        using(queue=new SpeechQueue(voice,CancellationToken.None,(clip,token,report)=>{
            report(clip.Frames);received.Add(queue.Current);
        })){
            foreach(char ch in phrase)queue.Feed(ch.ToString());
            queue.Finish();await queue.Completion;
            Verify(queue.Error==null && received.Select(c=>c.Text).SequenceEqual(expected) &&
                received.All(c=>phrase.Substring(c.From,c.To-c.From)==c.Text),
                "quote, ellipsis and combined punctuation stay with their sentence across streaming chunks");
        }
    }
    private static void CheckDialogueStyle(SettingsStore store) {
        const string old="你是录像店工作间的助手 Fairy，称呼对方为「主人」。用简短自然的中文回答，冷静机敏，偶尔幽默。你只能对话，无法查看或操作设备。";
        string file=Path.Combine(store.Folder,"services.dat");
        SettingsStore.WriteProtected(file,new{Persona=old,ChatUrl="https://api.deepseek.com",Model="deepseek-flash"});
        var migrated=store.Load();
        Verify(migrated.Persona.Contains("20") && migrated.Persona.Contains("120") && migrated.Persona.Contains("180")
            && migrated.Persona.Contains("详细") && migrated.Persona.Contains("录像店"),"warm persona varies length without capping explicit detail");
        Verify(migrated.Persona!=old && migrated.Persona.Contains("温和") && migrated.Persona.Contains("步骤"),
            "legacy stock style upgrades to warm conversation with actionable detail");
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var messages=(List<object>)Provider.ChatBody(migrated,new Turn[0],"今天累了",null,"")["messages"];
        string first=json.Serialize(messages[0]);
        Verify(messages.Count==2 && first.Contains("对话示例") && first.Contains("Fairy") && first.Contains("只想")
            && first.Contains("举例") && !first.Contains("用简短自然"),"examples guide tone without fabricating history");
        SettingsStore.WriteProtected(file,new{Persona="private-role",DialogueExamples="private-example",
            ChatUrl="https://api.deepseek.com",Model="deepseek-flash"});
        store.Save(store.Load());
        var custom=store.Load();
        string chat=json.Serialize(Provider.ChatBody(custom,new Turn[0],"你好",null,""));
        Verify(chat.Contains("private-role") && chat.Contains("private-example")
            && !Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("private-example"),
            "custom style and examples survive encrypted save and reload");
        var web=WebSearch.Plan(custom,"阅读 https://example.org/guide",true);
        string read=json.Serialize(Provider.ChatBody(custom,new Turn[0],"阅读 https://example.org/guide",web,"private-note"));
        Verify(!read.Contains("private-") && !read.Contains("简短中文") && read.Contains("deepseek_read_url"),
            "web reading keeps examples, notes and role private without imposing brief replies");
        SettingsStore.WriteProtected(file,new{Persona=old,DialogueExamples="",ChatUrl="https://api.deepseek.com",Model="deepseek-flash"});
        var manual=store.Load();
        Verify(manual.Persona==old && !json.Serialize(Provider.ChatBody(manual,new Turn[0],"你好",null,"")).Contains("对话示例"),
            "explicitly cleared examples stay off and deliberate style choices survive restart");
        SettingsStore.WriteProtected(file,new{Persona=Settings.PreviousPersona,DialogueExamples=Settings.PreviousExamples});
        var stock=store.Load();
        Verify(stock.Persona==Settings.DefaultPersona && stock.Examples==Settings.DefaultExamples &&
            stock.PrewarmCosy && !stock.KeepCosyReady,"0.4.13 stock text upgrades and keeps bounded GPU residency");
        SettingsStore.WriteProtected(file,new{Persona="自定义",DialogueExamples="",PrewarmCosy=false});
        var unchanged=store.Load();
        Verify(unchanged.Persona=="自定义" && unchanged.Examples=="" && !unchanged.PrewarmCosy && !unchanged.PrewarmCosyOnStartup,
            "keep customized text, empty examples and opted-out voice warmup");
        store.Forget();
    }
    private static void CheckPersonal(SettingsStore store,Settings s) {
        var book=new MemoryBook(store,s);
        book.RememberRound("我习惯喝无糖的茉莉茶。","这是助手的回答，不要保存。");
        Verify(book.Command("把我刚才说的记住")!=null && book.Notes=="我习惯喝无糖的茉莉茶。" &&
               book.Count==1,"long-term memory saves just the previous user statement");
        var readBack=new MemoryBook(store,s).Command("读取长期记忆");
        Verify(readBack=="1．我习惯喝无糖的茉莉茶。","long-term memory reads numbered notes after restart");
        Verify(book.Command("Fairy，请把我刚刚说的那句话存入长期记忆。").Contains("已经") &&
               book.Command("记住我刚才说的话").Contains("已经") && book.NoteCount==1,
               "memory references never save placeholders or duplicates");
        Verify(book.Command("帮我读取一下我的长期记忆！")==readBack && book.Command("你都记住了什么？")==readBack,
               "polite memory requests are handled locally");
        book.ClearRecent();
        Verify(book.Command("把我刚才说的记住").Contains("上一") && book.NoteCount==1 &&
               book.Command("读取长期记忆")==readBack,"missing previous turn never fabricates a memory");
        var prompt=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(
            Provider.ChatBody(s,book.History(),"我习惯喝什么？",null,book.Notes));
        Verify(prompt.Contains("我习惯喝无糖的茉莉茶。") && !prompt.Contains("这是助手的回答"),
               "long-term memory reaches normal chat without the recent conversation");
        Verify(book.Command("请把我喜欢蓝色写入长期记忆")!=null && book.Command("写入长期记忆：周末去游泳")!=null &&
               book.Command("读取长期记忆").EndsWith("2．我喜欢蓝色\n3．周末去游泳"),
               "explicit memory writes and numbered readback");
        Verify(book.Command("不要把我的信息记住")==null && book.Command("‘读取长期记忆’是什么意思")==null &&
               book.Command("记住这句话有用吗？")==null && book.Command("把我刚才说的记住了吗？")==null &&
               book.NoteCount==3,"negations, quotations and questions cannot change notes");
        book.RememberRound("读取长期记忆","不应该保存我。");
        Verify(book.Command("把我刚才说的记住").Contains("记住") && book.NoteCount==3,
               "an old memory command cannot become a note");
        book.RememberRound("短句一\r\n短句二","记住助手的回复");
        Verify(book.Command("帮我记住上一条消息")!=null && book.NoteCount==4 &&
               book.Notes.EndsWith("短句一 短句二"),"multiline memory stays a single note");
        book.SaveNotes("");book.ClearRecent();
        Verify(book.Command("读取长期记忆").Contains("没有长期记忆") &&
               book.Command("记住我刚才说的话").Contains("上一") && book.NoteCount==0,"empty memory has local guidance");
        Verify(book.Command("把这句话不要记住")==null && book.Command("记住你刚才说的").Contains("直接输入") &&
               book.NoteCount==0,"negative or assistant references cannot create a note");
        Verify(book.Command("我喜欢蓝色，请帮我记住。")!=null && book.Notes=="我喜欢蓝色",
               "explicit memory request after the statement saves just its content");
        book.RememberRound(new String('长',513),"回答");
        bool overLimit=false;
        try{book.Command("把我刚才说的记住");}catch(UserError e){overLimit=e.Message.Contains("512");}
        Verify(overLimit && new MemoryBook(store,s).Notes=="我喜欢蓝色","long notes rejected without partial writes");
        book.SaveNotes("");book.ClearRecent();
        Verify(book.Command("记住我喜欢清茶")!=null && book.Command("普通问题")==null,"only explicit note commands are local");
        Verify(book.Command("记住了吗？")==null && book.Command("记住了什么？").Contains("清茶") &&
               book.NoteCount==1,"questions cannot add unwanted notes");
        for(int i=0;i<8;i++)book.RememberRound("问题"+i,"回答"+i);
        var restored=new MemoryBook(store,s);
        Verify(restored.History().Count==6 && restored.History()[0].Question=="问题2" &&
            restored.History()[5].Answer=="回答7" && restored.Notes=="我喜欢清茶","six most recent complete turns and notes survive reload");
        var path=Directory.GetFiles(store.Folder,"memory-*.dat").Single();
        Verify(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("我喜欢清茶"),"memory encrypted on disk");
        var other=new Settings{ChatUrl=s.ChatUrl,ChatKey="different",Model=s.Model};
        Verify(new MemoryBook(store,other).NoteCount==0 && new MemoryBook(store,other).Count==0,"provider account isolation");
        restored.ClearRecent();
        book=new MemoryBook(store,s);
        Verify(book.Count==0 && book.NoteCount==1 && book.Command("查看记忆").Contains("清茶"),"independent conversation reset");
        book.Command("忘记 1");
        Verify(new MemoryBook(store,s).NoteCount==0,"explicit forgetting");
        File.WriteAllBytes(path,new byte[]{1,2,3});
        var broken=new MemoryBook(store,s);
        bool rejectedRead=false,rejectedWrite=false;
        try{broken.Command("读取长期记忆");}catch(UserError){rejectedRead=true;}
        try{broken.Command("记住我喜欢蓝色");}catch(UserError){rejectedWrite=true;}
        Verify(broken.Failed && rejectedRead && rejectedWrite && File.ReadAllBytes(path).SequenceEqual(new byte[]{1,2,3}),
               "unreadable memory reports a failure and remains intact");
        MemoryBook.ForgetProfiles(store);
        var report=new WebSearch();
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        report.Read(null,json.DeserializeObject("{\"annotations\":[{\"type\":\"url_citation\",\"url_citation\":{\"url\":\"https://example.org/\",\"title\":\"来源\"}},{\"type\":\"url_citation\",\"url_citation\":{\"url\":\"file:///local\"}}]}"));
        Verify(report.Status=="searched" && report.Sources.Length==1 && report.Sources[0].title=="来源","only HTTPS citations on search turns");
        Verify(!WebSearch.Supported(s) && WebSearch.Supported(new Settings{ChatUrl="https://api.deepseek.com/v1"}),"DeepSeek tools only on the official API");
        CheckOnline(json);
        Verify(DesktopStartup.Command.EndsWith("CloudTide.FairyInput.exe\" --startup"),"login starts only the installed Fairy executable");
    }
    private static void CheckOnline(System.Web.Script.Serialization.JavaScriptSerializer json){
        var read=new WebSearch();
        read.Read(json.DeserializeObject("{\"server_tool_event\":{\"type\":\"call_completed\",\"call\":{\"type\":\"deepseek_read_url\",\"status\":\"completed\",\"page\":{\"title\":\"公开文档\",\"url\":\"https://example.com/news\"}}}}"),null);
        Verify(read.Used && read.Sources.Length==1 && read.Sources[0].title=="公开文档","completed public page carries a reference");
        var bad=new WebSearch();
        bad.Read(json.DeserializeObject("{\"server_tool_event\":{\"type\":\"call_completed\",\"call\":{\"type\":\"deepseek_read_url\",\"status\":\"failed\"}}}"),null);
        Verify(!bad.Used && bad.Status=="failed","failed link not presented as read");
        var official=new Settings{ChatUrl="https://api.deepseek.com",Model="deepseek-flash",Persona="private-role"};
        foreach(string input in new[]{"Python 3 现在哪个稳定版可以下载？请以 python.org 为准。","绝区零现在池子里有谁？","哪款手机刚被苹果下架了？"}){
            var candidate=WebSearch.Plan(official,input,false);
            Verify(candidate!=null && candidate.Offer && !candidate.Direct,"model sees tool without a trigger word: "+input);
        }
        Verify(WebSearch.Plan(new Settings{ChatUrl=official.ChatUrl,Model="other"},"上海明天的天气",false)==null,
            "automatic tool use limited to the documented model");
        Verify(json.Deserialize<Settings>("{}").AutoWeb && !json.Deserialize<Settings>(json.Serialize(new Settings{AutoWeb=false})).AutoWeb,
            "upgrade default and manual-only preference survive serialization");
        foreach(var q in new[]{"帮我查一下相机的资料","搜索量子计算的相关论文","上海明天会下雨吗","今天的科技新闻",
            "请收集相关资料","查询今天的汇率","明天北京天气如何","现在几点有高铁","这个游戏最新版本是什么","需要联网核实这个问题",
            "帮我搜下 Fairy 的设定","查下绝区零新活动","上海现在多少度","现在显卡什么价格","最近有什么新电影","找一些关于天文的资料"})
            Verify(WebSearch.Plan(official,q,false)!=null,"automatic lookup "+q);
        foreach(var q in new[]{"今天我很开心","把上文整理成三句话","我喜欢看天气预报","你刚才说什么",
            "今天天气真好","写一篇新闻稿","帮我把上面的资料总结一下","指数函数是什么"}){
            var ordinary=WebSearch.Plan(official,q,false);
            Verify(ordinary.Offer && !ordinary.Direct && ordinary.DisplayStatus(false)=="" && ordinary.DisplayStatus(true)=="","ordinary chat without a search indicator "+q);
        }
        foreach(var q in new[]{"不要联网，帮我找资料","不用搜索，今天的新闻","不要去网上查，明天会下雨吗","别搜，凭记忆讲讲汇率"})
            Verify(WebSearch.Plan(official,q,false)==null,"user disabled tools "+q);
        var task=WebSearch.Plan(official,"请阅读 https://example.com/news 这篇文章",false);
        Verify(task.ReadLinks && !task.Search,"read-only request does not offer extra search");
        var call=new{type="deepseek_read_url",status="completed",page=new{title="公开文档",url="https://example.com/news"}};
        var failed=new{type="deepseek_read_url",status="failed"};
        string sse="data: "+json.Serialize(new{choices=new[]{new{server_tool_event=new{type="call_completed",call=call}}}})+"\n\n"+
            "data: "+json.Serialize(new{choices=new[]{new{delta=new{content="读完了。"},finish_reason="stop"}}})+"\n\ndata: [DONE]\n\n";
        string mixed=json.Serialize(new{choices=new[]{new{message=new{content="部分完成。",server_tool_calls=new[]{new{calls=new object[]{call,failed}}}}}}});
        using(var req=new ApiRequest("网页阅读",new Uri("http://127.0.0.1/"),"",ApiLimits.Search,CancellationToken.None)){
            req.ReceivedHeaders();
            var text=Provider.ReadReply(new MemoryStream(Encoding.UTF8.GetBytes(sse)),x=>{},req,task).GetAwaiter().GetResult();
            Verify(text=="读完了。" && task.ReadPage && task.Status=="read" && task.Sources.Length==1,"streamed page read with a source");
            var subset=new WebSearch();
            Provider.ReadReply(new MemoryStream(Encoding.UTF8.GetBytes(mixed)),x=>{},req,subset).GetAwaiter().GetResult();
            Verify(subset.Status=="partial" && subset.Sources.Length==1,"only completed links in a partial non-streaming response");
        }
        var body=Provider.ChatBody(official,new[]{new Turn("private-query","private-answer")},"本次问题",task,"private-note");
        string payload=json.Serialize(body);
        Verify(!payload.Contains("private-") && payload.Contains("deepseek_read_url") && payload.Contains("本次问题"),"link tools omit private history, persona and notes");
        var search=WebSearch.Plan(official,"请查一下北京的天气",false);
        Verify(search.Direct && !search.Offer,"direct lookup bypasses model decision");
        var auto=WebSearch.Plan(official,"绝区零现在池子里有谁？",false);
        payload=json.Serialize(Provider.ChatBody(official,new Turn[0],"绝区零现在池子里有谁？",auto,"private-note"));
        Verify(payload.Contains("search_web") && !payload.Contains("deepseek_web_search") && payload.Contains("private-note"),"only the private chat model receives the decision tool and context");
        TestSearchSequence(official).GetAwaiter().GetResult();
        official.AutoWeb=false;
        Verify(WebSearch.Plan(official,"不要联网，明天上海天气怎么样",true)==null,"message opt-out overrides the globe button");
        Verify(WebSearch.Plan(new Settings{ChatUrl="https://example.org/v1"},"今天天气怎么样",false)==null,"no provider switch for compatible chat");
        Verify(WebSearch.Plan(official,"请阅读 https://example.org/news",false)==null,"no automatic link reading when disabled");
        Verify(WebSearch.Plan(official,"北京天气",false)==null && WebSearch.Plan(official,"北京天气",true)!=null &&
            WebSearch.Plan(official,"联网搜索 北京天气",false)!=null,"manual mode remains available");
        foreach(var q in new[]{"阅读 https://localhost/api","阅读 https://127.0.0.1/data","阅读 http://example.org/a",
            "阅读 https://example.org/a?token=private","阅读 https://name:pw@example.org/page"}){
            try{WebSearch.Plan(official,q,true);throw new Exception("unsafe link accepted");}catch(UserError){}
        }
        var watch=new RendererWatch();
        Verify(!watch.Changed("a") && !watch.Changed("a") && !watch.Changed("") && watch.Changed("b") && !watch.Changed("b"),
            "restore on renderer replacement only, never on an unchanged desktop");
    }
    // An in-memory HTTP transport exercises the same endpoints, payloads, streaming
    // parser and cancellation paths without connecting to a remote provider.
    private sealed class SearchFixture:System.Net.Http.HttpMessageHandler
    {
        internal readonly List<string> paths=new List<string>(),bodies=new List<string>();
        internal string scenario;
        internal WebSearch web;
        internal CancellationTokenSource cancel;
        internal bool showedPending;
        protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken token)
        {
            string path=request.RequestUri.AbsolutePath;
            paths.Add(path);bodies.Add(await request.Content.ReadAsStringAsync());
            string data;
            if(path=="/v1/tools/search"){
                showedPending=web.DisplayStatus(false)=="pending";
                if(scenario=="cancel")cancel.Cancel();
                if(scenario=="failure")return new System.Net.Http.HttpResponseMessage(HttpStatusCode.ServiceUnavailable){Content=new System.Net.Http.StringContent("sensitive")};
                data=scenario=="empty"?"{\"results\":[]}":
                    "{\"results\":[{\"title\":\"官网\",\"summary\":\"公开摘要\",\"url\":\"https://example.com/news\"},"+
                    "{\"url\":\"https://example.com/news\",\"snippet\":\"重复\"},{\"url\":\"http://localhost/\",\"summary\":\"无效来源\"}]}";
            }else if(scenario=="chat" || paths.Count>1 && scenario!="repeat"){
                data="{\"choices\":[{\"message\":{\"content\":\"答复完成。\"},\"finish_reason\":\"stop\"}]}";
            }else if(scenario.StartsWith("follow-")){
                var json=new System.Web.Script.Serialization.JavaScriptSerializer();
                Func<object,string,string> chunk=(delta,finish)=>"data: "+json.Serialize(new{choices=new[]{new{delta=delta,finish_reason=finish}}})+"\n\n";
                Func<int,string,string,object> tool=(i,name,arg)=>new{index=i,type="function",function=new{name=name,arguments=arg}};
                var first=tool(0,"search_web","{\"query\":\"绝区零 游戏活动\"}");
                var next=tool(1,"search_web","{\"query\":\"private-note\"}");
                if(scenario=="follow-multi"){
                    data=json.Serialize(new{choices=new[]{new{message=new{tool_calls=new[]{first,next}},finish_reason="tool_calls"}}});
                }else if(scenario=="follow-stream"){
                    data=chunk(new{tool_calls=new[]{tool(2,"search_","{\"qu"),tool(0,"search_web","{\"query\":")}},null)+
                         chunk(new{tool_calls=new[]{tool(0,"search_web","\"游戏活动\"}")}},null)+
                         chunk(new{tool_calls=new[]{tool(2,"web","ery\":\"绝区零 游戏活动\"}")}},null)+
                         chunk(new{},"tool_calls")+"data: [DONE]\n\n";
                }else{
                    string arg=scenario=="follow-empty"?"{}":scenario=="follow-blank"?"{\"query\":\"\"}":
                        scenario=="follow-extra"?"{\"query\":\"游戏活动\",\"extra\":\"private-note\"}":"{\"query\":";
                    data=chunk(new{tool_calls=new[]{tool(0,"search_web",arg)}},"tool_calls")+"data: [DONE]\n\n";
                }
            }else if(scenario=="json" || scenario=="repeat"){
                data="{\"choices\":[{\"message\":{\"tool_calls\":[{\"type\":\"function\",\"function\":{\"name\":\"search_web\",\"arguments\":\"{\\\"query\\\":\\\"private-note\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}";
            }else{
                var json=new System.Web.Script.Serialization.JavaScriptSerializer();
                Func<object,string,string> chunk=(delta,finish)=>"data: "+json.Serialize(new{choices=new[]{new{delta=delta,finish_reason=finish}}})+"\n\n";
                string name=scenario=="unknown"?"other_":"search_";
                data=chunk(new{tool_calls=new[]{new{index=0,id="mock1",type="function",function=new{name=name,arguments="{\"que"}}}},null)+
                    chunk(new{tool_calls=new[]{new{index=0,function=new{name="web",arguments="ry\":\"绝区零 池子\"}"}}}},null)+
                    (scenario=="partial"?"":chunk(new{},"tool_calls"))+"data: [DONE]\n\n";
            }
            return new System.Net.Http.HttpResponseMessage(HttpStatusCode.OK){Content=new System.Net.Http.StringContent(data,Encoding.UTF8,
                data.StartsWith("data:")?"text/event-stream":"application/json")};
        }
    }
    private static async Task TestSearchSequence(Settings s)
    {
        var follow=WebSearch.Plan(s,"游戏活动",false);
        foreach(var previous in new[]{"之前的私人内容","《绝区零》和《原神》","我的密码和绝区零","不要联网，绝区零","《私人笔记》","https://example.org/绝区零"}){
            follow.ResolveTopic("游戏活动",new[]{new Turn("原神",""),new Turn(previous,"绝区零")});
            Verify(follow.Topic=="" && follow.SearchText("游戏活动")=="游戏活动","no topic from ambiguous, sensitive or earlier context "+previous);
        }
        follow.ResolveTopic("最近的活动呢？",new[]{new Turn("绝区零现在有哪些内容？","")});
        Verify(follow.SearchText("最近的活动呢？")=="绝区零 最近的活动呢？","bare game name for short follow-up");
        follow.ResolveTopic("原神游戏活动",new[]{new Turn("绝区零","")});
        Verify(follow.Topic=="","new subject supersedes old topic");
        follow.ResolveTopic("游戏活动",new[]{new Turn("游戏《星际漫游》","")});
        Verify(follow.Topic=="星际漫游","explicit public game title");
        follow.ResolveTopic("游戏活动",new Turn[0]);
        Verify(follow.Topic=="","no topic after history is cleared");
        foreach(string scenario in new[]{"follow-multi","follow-stream","follow-empty","follow-blank","follow-extra","follow-malformed"}){
            string input="游戏活动";
            var web=WebSearch.Plan(s,input,false);
            var fake=new SearchFixture{web=web,scenario=scenario};
            using(var client=new System.Net.Http.HttpClient(fake)){
                string answer=null,error="";
                try{
                    answer=await Provider.Chat(s,new[]{new Turn("private-question 我想了解《绝区零》","private-answer")},input,
                        part=>{},CancellationToken.None,web,"private-note",null,client);
                }catch(UserError e){error=e.Message;}
                Verify(answer=="答复完成。" && fake.paths.Count==3 && fake.paths.Count(p=>p=="/v1/tools/search")==1 &&
                    fake.bodies[1].Contains("绝区零 游戏活动") && fake.bodies[2].Contains("绝区零") &&
                    fake.bodies.Skip(1).All(b=>!b.Contains("private-")) && web.Sources.Length==1,
                    "one contextual search for 游戏活动 "+scenario+" "+error);
            }
        }
        const string q="绝区零现在池子里有谁？";
        foreach(string scenario in new[]{"stream","json","chat","direct","unknown","partial","empty","cancel","repeat","failure"}){
            string input=scenario=="chat"?"今天我很开心":q;
            var web=WebSearch.Plan(s,input,scenario=="direct");
            using(var stop=new CancellationTokenSource()){
                var fake=new SearchFixture{web=web,scenario=scenario,cancel=stop};
                using(var client=new System.Net.Http.HttpClient(fake)){
                    var chunks=new StringBuilder();
                    string answer=null;bool cancelled=false;string error="";
                    try{
                        answer=await Provider.Chat(s,new[]{new Turn("private-question","private-answer")},input,
                            part=>chunks.Append(part),stop.Token,web,"private-note",null,client);
                    }catch(OperationCanceledException){cancelled=true;}
                    catch(UserError e){error=e.Message;}
                    if(scenario=="chat"){
                        Verify(answer=="答复完成。" && fake.paths.Count==1 && fake.bodies[0].Contains("private-question") &&
                            !web.Invoked && web.DisplayStatus(true)=="","model can chat with memory and no search request");
                    }else if(scenario=="stream" || scenario=="json" || scenario=="direct"){
                        int at=scenario=="direct"?0:1;
                        Verify(answer=="答复完成。" && answer==chunks.ToString() && fake.paths.Count==at+2 &&
                            fake.paths[at]=="/v1/tools/search" && fake.paths[at+1]=="/chat/completions" &&
                            fake.bodies[at].Contains(scenario=="stream"?"绝区零 池子":q) &&
                            fake.bodies.Skip(at).All(b=>!b.Contains("private-") && !b.Contains("\"tools\"")) &&
                            fake.bodies[at+1].Contains("公开摘要") && !fake.bodies[at+1].Contains("无效来源") &&
                            fake.showedPending && web.DisplayStatus(true)=="searched" && web.Sources.Length==1,
                            "search, evidence isolation, one sourced answer "+scenario+" "+error);
                    }else{
                        int expected=scenario=="unknown"||scenario=="partial"?1:scenario=="repeat"?3:2;
                        Verify(answer==null && chunks.Length==0 && fake.paths.Count==expected && fake.paths.Count(p=>p=="/v1/tools/search")<=1 &&
                            (scenario=="cancel"?cancelled:error.Length>0 && !error.Contains("sensitive")),"no extra attempt or fabricated response "+scenario);
                    }
                }
            }
        }
    }
    private static async Task CheckCosyVoice(string root) {
        var s=new Settings { Mode=OutputMode.CosyVoice3, CosyVoiceRoot=root };
        s.ValidateSpeech();
        var worker=typeof(CosyVoice).GetField("worker",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var results=new List<byte[]>();
        var sw=System.Diagnostics.Stopwatch.StartNew();
        using(var cancel=new CancellationTokenSource(150000))
        using(var queue=new SpeechQueue(s,cancel.Token,(clip,t,progress)=>{
            progress(clip.Frames);
            results.Add(clip.Data);
            Console.WriteLine("Local sentence received at "+sw.ElapsedMilliseconds+" ms");
        })) {
            for(int i=0;i<100 && worker.GetValue(null)==null;i++)await Task.Delay(25);
            Verify(worker.GetValue(null)!=null && results.Count==0 && queue.Current==null,
                "local model starts while waiting for text, no speech or cue yet");
            queue.Feed("你好，主人。工作间的语音系统已就绪。");
            queue.Finish();
            await queue.Completion;
            if(queue.Error!=null)throw new Exception(queue.Error);
        }
        Verify(results.Count==2,"two queued sentences from the configured local voice");
        foreach(var data in results) {
            Audio.CheckWave(data);
            int peak=0;
            for(int pos=44;pos<data.Length-1;pos+=2)peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(data,pos)));
            Verify(data.Length>12000 && BitConverter.ToInt32(data,24)==24000 && peak>200,
                "non-silent 24 kHz PCM, "+data.Length+" bytes, peak "+peak);
        }
        var proc=(System.Diagnostics.Process)worker.GetValue(null);
        using (var handle=System.Diagnostics.Process.GetProcessById(proc.Id))
        using (var cancel=new CancellationTokenSource(100)) {
            try {
                await CosyVoice.Speak(s,"这句话用于检查能否及时中断本地合成。",cancel.Token);
                throw new Exception("Expected synthesis to be cancelled");
            } catch(OperationCanceledException) {}
            Verify(handle.WaitForExit(6000),"cancellation releases the local voice worker");
        }
    }
    public static int Main(string[] args) {
        Console.OutputEncoding = Encoding.UTF8;
        try {
            Check(args[0],args[1]).GetAwaiter().GetResult();
            if(args.Length==3)CheckCosyVoice(args[2]).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e);return 1; }
        finally { CosyVoice.Stop(); }
    }
}
