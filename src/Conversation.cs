using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// The wallpaper owns the input and subtitles. The extension loads encrypted
// context locally, so previous questions do not travel over the wallpaper link.
internal sealed class WallCommand
{
    public string op {get;set;}
    public string action {get;set;}
    public long due {get;set;}
    public int gain {get;set;}
    public string session {get;set;}
    public string generation {get;set;}
    public int seq {get;set;}
    public string text {get;set;}
    public bool search {get;set;}
    public bool expressions {get;set;}
    public bool calls {get;set;}
    public string recipient {get;set;}
    public string dial {get;set;}
    public bool quiet {get;set;}
    public bool once {get;set;}
    public double left {get;set;}
    public double top {get;set;}
    public double width {get;set;}
    public double height {get;set;}
    public int offset {get;set;}
    public int ack {get;set;}
    internal string pair;
}

internal sealed partial class FairyInput
{
    private string peer, generation=Guid.NewGuid().ToString("N"), phase="idle", problem="";
    private SpeechCue lastCue;
    private MemoryBook book;
    private WebSearch web;
    private bool localCommand;
    private int sequence, editId, lastSend;
    private string committed,inputSource;
    private bool submitEdit, mutedTurn, completed, releaseVoiceWhenIdle;
    private DateTime lastPoll, recordingAt;
    private WallpaperEditor ime;
    private Microphone capture;
    private CancellationTokenSource operation,previewRequest;
    private SpeechQueue output;
    private StringBuilder reply=new StringBuilder();
    private List<object> eyes;
    private void ResetReply()
    {
        reply=new StringBuilder();deskProposal=null;
        eyes=null;
        completed=false;
    }
    private readonly JavaScriptSerializer serializer=new JavaScriptSerializer();
    private static string Explain(Exception ex)
    {
        return ex is UserError?ex.Message:"服务暂不可用，请检查扩展设置和设备。";
    }
    private void StopPreview()
    {
        var old=previewRequest;previewRequest=null;
        if(old!=null)old.Cancel();
        preview.Text="试听";
        if(phonePreview!=null)phonePreview.Text="试听";
        if(previewOriginal!=null)previewOriginal.Text="试听原声";
    }
    private void Preview(){
        if(previewRequest!=null){StopPreview();SetStatus("试听已停止");return;}
        try{PreviewSpeech(ReadSettings(),"你好，主人，工作间的语音系统已就绪。",preview);}
        catch(UserError ex){SetStatus(ex.Message,true);}
    }
    private async void PreviewSpeech(Settings profile,string sample,Tool source)
    {
        if(previewRequest!=null){StopPreview();SetStatus("试听已停止");return;}
        if(Busy){SetStatus("请先结束壁纸中的当前操作",true);return;}
        var request=previewRequest=new CancellationTokenSource();
        try {
            profile.ValidateSpeech();
            SetStatus(profile.Mode==OutputMode.CosyVoice3?"正在用 CosyVoice3 合成试听语音…":"正在试听");
            source.Text="停止试听";
            using(var queue=new SpeechQueue(profile,request.Token,opening:profile.Contact!=null)) {
                queue.Feed(sample);queue.Finish();
                await queue.Completion;
                if(previewRequest==request && profile.Contact!=null && profile.Contact.LocalVoice){
                    if(profile.Owner==null && profile.PreparedVoice!=null)
                        previewVoices[profile.Contact.SpeakerKey]=profile.PreparedVoice;
                    ShowVoiceDetails(profile.PreparedVoice);
                }
                if(previewRequest==request)SetStatus(queue.Error??"试听完成",queue.Error!=null);
            }
        } catch(Exception ex) {if(previewRequest==request)SetStatus(Explain(ex),true);}
        finally {if(previewRequest==request){previewRequest=null;source.Text="试听";}request.Dispose();}
    }
    private bool Busy {get{return operation!=null||capture!=null;}}
    private void CancelAll()
    {
        if(cacheWork!=null)cacheWork.Cancel();
        if(operation!=null && modelResult=="请求中")modelResult="已取消";
        ResumeSpeech();StopMail();deskProposal=null;
        if(OriginalCall)EndCall();
        StopPreview();
        if(ime!=null)ime.Dismiss();
        if(capture!=null){capture.Dispose();capture=null;tray.Text=Text;}
        var old=operation;operation=null;output=null;
        if(old!=null)old.Cancel();
        phase="idle";problem="";lastCue=null;web=null;localCommand=false;
    }
    private void NewContext()
    {
        CancelAll();EndCall();committed=null;lastSend=0;ResetReply();
        generation=Guid.NewGuid().ToString("N");
    }
    private void ResetWeb()
    {
        NewContext();peer=null;
    }
    private void SetVoiceAwake(bool awake)
    {
        releaseVoiceWhenIdle=!awake;
        if(!awake){StopGreetingPreparation();ReleaseVoiceIfIdle();return;}
        if(!dirty && settings.PrewarmCosy && previewRequest==null && output==null){
            CosyVoice.Prepare(settings);
            PrepareGreetingsOnWake();
        }
    }
    private void ReleaseVoiceIfIdle()
    {
        // An accepted turn can still be waiting for its first sentence. Let
        // the queue finish and allow a new wake to cancel a deferred release.
        if(!releaseVoiceWhenIdle || previewRequest!=null || (output!=null && !mutedTurn))return;
        releaseVoiceWhenIdle=false;
        CosyVoice.Stop();
    }
    private void TickWeb()
    {
        DailyTick();ReleaseVoiceIfIdle();
        var now=DateTime.UtcNow;
        if(peer!=null && (endpoint.Expired || (now-lastPoll).TotalSeconds>6)) {
            ResetWeb();return;
        }
        if(capture!=null && (now-recordingAt).TotalSeconds>=30) {
            CancelAll();problem="录音已满 30 秒，本次录音已取消。";
        }
    }
    private void ConfirmInput(string value,bool enter,bool escape=false)
    {
        editId++;committed=value;submitEdit=enter;inputSource=escape?"escape":"ime";
    }
    // Independent signed controls must never seize the IME, start a model
    // request, finish pairing or reset an existing conversation.
    internal sealed class DeskNote {
        public string id="",title="";
        public long due=0;
    }
    internal sealed class DeskState {
        public List<DeskNote> notes=new List<DeskNote>();
        public int volume=100;
    }
    private string DeskPath { get {return System.IO.Path.Combine(store.Folder,"desk.dat");} }
    private void RestoreGain(){
        try{Playback.Gain=Math.Max(0,Math.Min(100,SettingsStore.ReadProtected<DeskState>(DeskPath).volume));}
        catch(Exception){Playback.Gain=100;}
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    private DateTime lastTransport;
    private string DeskRequest(WallCommand cmd){
        if(!linked)return null;
        try{
            if(cmd.action=="wallReady" || cmd.action=="health")return WallHealth(cmd);
            lastDesk=DateTime.UtcNow;
            if(cmd.action!=null && cmd.action.StartsWith("life",StringComparison.Ordinal))return LifeRequest(cmd);
            if(cmd.action=="directory")return serializer.Serialize(new {contacts=dirty?null:PhoneList(),dirty=dirty});
            if(cmd.action=="prev" || cmd.action=="playpause" || cmd.action=="next"){
                var now=DateTime.UtcNow;
                if((now-lastTransport).TotalMilliseconds<300)return "{}";
                lastTransport=now;
                byte key=(byte)(cmd.action=="prev"?0xb1:cmd.action=="next"?0xb0:0xb3);
                keybd_event(key,0,1,UIntPtr.Zero);keybd_event(key,0,3,UIntPtr.Zero);
                return serializer.Serialize(new {sent=true});
            }
            var desk=SettingsStore.ReadProtected<DeskState>(DeskPath);
            bool save=true;
            switch(cmd.action){
                case "agenda":save=false;break;
                case "gain":
                    if(cmd.gain<0 || cmd.gain>100)return null;
                    desk.volume=cmd.gain;break;
                case "add":
                    if(String.IsNullOrWhiteSpace(cmd.text) || cmd.text.Length>96 ||
                        cmd.due<0 || cmd.due>253402300799999L)return null;
                    if(desk.notes.Count>=32)return serializer.Serialize(new {error="待办已满，请先完成几项。"});
                    desk.notes.Add(new DeskNote{id=Guid.NewGuid().ToString("N"),title=cmd.text.Trim(),due=cmd.due});break;
                case "finish":desk.notes.RemoveAll(n=>n.id==cmd.text);break;
                default:return null;
            }
            if(save)SettingsStore.WriteProtected(DeskPath,desk);
            Playback.Gain=Math.Max(0,Math.Min(100,desk.volume));
            return serializer.Serialize(new {notes=desk.notes,volume=Playback.Gain});
        }catch(Exception){return serializer.Serialize(new {error="本机工作台读写失败，原有记录已保留。"});}
    }
    private string ProcessWeb(WallCommand cmd)
    {
        if(!endpoint.IsCurrent(cmd.pair) || IsDisposed || cmd.seq<=0)return null;
        if(cmd.op=="device")return DeskRequest(cmd);
        if(cmd.op=="wake" || cmd.op=="sleep"){
            // Signed screen hints are independent of the editor. They require
            // an established pairing and must never complete an invitation,
            // take over a live session or return any conversation data.
            if(!linked)return null;
            SetVoiceAwake(cmd.op=="wake" && !cmd.quiet);
            return "{}";
        }
        if(cmd.op=="open") {
            CancelAll();
            EndCall();peer=cmd.session;sequence=0;lastSend=0;editId=0;committed=null;ResetReply();
            ConfirmPairing(cmd.pair);
            SetVoiceAwake(!cmd.quiet);
            // A wallpaper interaction never opens the configuration window.
            if(Visible && !dirty)Hide();
        }
        if(peer!=cmd.session || cmd.seq<=sequence)return null;
        sequence=cmd.seq;lastPoll=DateTime.UtcNow;
        // Discard an in-flight command for an old provider. The next signed
        // response also tells the page to remove that provider's context.
        if(cmd.op!="open" && cmd.op!="close" && cmd.generation!=generation)cmd.op="poll";
        if(cmd.ack==editId)committed=null;
        if(cmd.op!="poll")problem="";
        try {
            switch(cmd.op) {
                case "open":case "poll":break;
                case "hangup":
                    CheckRecipient(cmd);
                    if(callProfile==null)break;
                    CancelAll();EndCall();ResetReply();committed=null;
                    break;
                case "close":case "clear":
                    if(cmd.op=="clear")CheckRecipient(cmd);
                    CancelAll();committed=null;ResetReply();
                    if(cmd.op=="clear"){ActiveBook.ClearRecent();UpdateMemoryInfo();}
                    else EndCall();
                    break;
                case "edit":
                case "layout":
                    if(Busy || (cmd.text??"").Length>Settings.MaxInput || !(cmd.left>=0 && cmd.top>=0 &&
                        cmd.width>0 && cmd.height>0 && cmd.left+cmd.width<=1.01 && cmd.top+cmd.height<=1.01))
                        throw new UserError("暂时无法输入。");
                    if(cmd.op=="layout"){if(ime!=null)ime.Place(cmd);break;}
                    if(ime==null)ime=new WallpaperEditor();
                    ime.Begin(cmd);break;
                case "commit":
                    if(ime!=null)ime.Commit();
                    break;
                case "send":
                    if(Busy)throw new UserError("请先停止上一次请求。");
                    // A read-only poll can identify the outcome even if the send response was lost.
                    lastSend=cmd.seq;
                    ResetReply();lastCue=null;web=null;localCommand=false;
                    if(cmd.expressions)eyes=new List<object>(3);
                    if(dirty)throw new UserError("请先保存或撤销扩展中的设置更改。");
                    if(ime!=null)ime.Dismiss();
                    StopPreview();StartModel(cmd);break;
                case "barge":BeginInterruption();break;
                case "bargeRelease":FinishInterruption();break;
                case "resume":ResumeSpeech();break;
                case "takeover":if(barge=="confirm"){CancelAll();ResetReply();}break;
                case "stop":CancelAll();break;
                case "mute":
                    if(cmd.quiet && output!=null) {
                        ResumeSpeech();
                        mutedTurn=true;output.Stop();lastCue=null;
                        if(operation!=null && phase!="dialing")phase="reply";
                    }
                    if(!cmd.once)SetVoiceAwake(!cmd.quiet);
                    break;
                case "record":
                    StopMail();
                    if(cmd.calls)CheckRecipient(cmd);
                    if(!settings.UseMicrophone || Busy || dirty || OriginalCall)throw new UserError("请先启用并保存语音输入设置。");
                    if(ime!=null)ime.Commit();
                    StopPreview();capture=new Microphone();recordingAt=DateTime.UtcNow;
                    tray.Text="Fairy · 正在录音";phase="recording";break;
                case "release":
                    if(capture!=null && barge=="")FinishRecording();
                    break;
                default:return null;
            }
        } catch(Exception ex) {problem=Explain(ex);}
        string delta;var buffer=reply;object[] expressions;
        lock(buffer) {
            int start=Math.Max(0,Math.Min(buffer.Length,cmd.offset));
            delta=buffer.ToString(start,buffer.Length-start);
            expressions=eyes==null || eyes.Count==0?null:eyes.ToArray();
        }
        // Current changes only after the device reaches audible samples.
        // A prepared future clip must never advance the wallpaper.
        var cue=mutedTurn?null:output==null?lastCue:output.Current;
        bool waiting=output!=null && !mutedTurn && output.Error==null;
        object speech=cue!=null?cue.Snapshot():waiting?(object)new {id=0,
            warming=ActiveProfile.Mode==OutputMode.CosyVoice3 && (CosyVoice.Preparing || ActiveProfile.Contact!=null)}:null;
        if(ime!=null)ime.Poll(Visible && ContainsFocus,ConfirmInput);
        bool editing=ime!=null && ime.Editing;
        string packet=serializer.Serialize(new {
            barge=barge,interruption=alternate,proposal=deskProposal,phase=cue!=null && !cue.Finished?"speaking":phase,delta=delta,done=completed,error=problem,
            meter=(output!=null || OriginalCall)?Playback.Meter:null,
            recordingText=OriginalCall && phase=="original"?recordingText:null,
            speech=speech,spoken=cue==null?"":cue.Text,expressions=expressions,
            ready=settings.Model!=""&&!dirty,canDial=cmd.calls&&!dirty,
            tts=ActiveProfile.Mode!=OutputMode.Silent || (cmd.calls && callProfile==null &&
                Array.Exists(settings.Contacts,c=>c.Live?c.Voice!="text":c.Recordings.Length>0)),
            contacts=cmd.calls && (cmd.op=="open" || cmd.generation!=generation)?PhoneList():null,
            contact=callProfile==null?null:PublicContact(callProfile.Contact),
            mic=settings.UseMicrophone && !dirty && !OriginalCall,captions=true,
            generation=generation,editing=editing,edit=editId,sendSeq=lastSend,
            rows=editing?ime.Rows:1,chars=editing?ime.Length:0,
            memory=true,recent=ActiveBook.Count,command=localCommand,webAvailable=callProfile==null && WebSearch.Supported(settings),
            searchStatus=web==null?"":web.DisplayStatus(completed),reading=web!=null && web.ReadLinks,
            sources=web!=null && completed?web.Sources:null,
            value=committed,source=inputSource,enter=submitEdit && committed!=null
        });
        if(cmd.op=="close")peer=null;
        return packet;
    }
    private void StartModel(WallCommand cmd)
    {
        if(String.IsNullOrWhiteSpace(cmd.text)||cmd.text.Length>Settings.MaxInput)throw new UserError("请输入 1 到 32768 个字符。");
        string text=cmd.text.Trim();
        if(cacheWork!=null)cacheWork.Cancel();StopMail();if(HandleCallCommand(cmd,text))return;
        string response=ActiveBook.Command(text);
        if(response!=null){
            if(callProfile==null)RefreshNotes();
            localCommand=true;reply.Append(response);completed=true;phase="idle";return;
        }
        if(callProfile!=null){
            eyes=null;
            Generate(callProfile,callBook.HistoryFor(text),text,cmd.quiet);
            return;
        }
        settings.ValidateChat();
        // Private recall/save requests must not become public queries, even
        // when they begin with 查询 or the globe was left on.
        var plan=MemoryTools.Personal(text)?null:WebSearch.Plan(settings,text,cmd.search);
        if(plan!=null){
            string query=WebSearch.Query(text);
            if(query=="")throw new UserError("请在「联网搜索」后填写问题。");
            web=plan;
            Generate(settings,plan.Offer||plan.Direct?book.HistoryFor(query??text):new List<Turn>(),query??text,cmd.quiet);
            return;
        }
        Generate(settings,book.HistoryFor(text),text,cmd.quiet);
    }
    private async void Generate(Settings profile,List<Turn> context,string question,bool quiet)
    {
        var request=operation=new CancellationTokenSource();
        var search=web;
        var timer=System.Diagnostics.Stopwatch.StartNew();VoiceDesk.First=-1;modelResult="请求中";
        var buffer=reply;phase="thinking";mutedTurn=quiet;
        SpeechQueue queue=null;
        try {
            if(!quiet && profile.Mode!=OutputMode.Silent) {
                queue=output=new SpeechQueue(profile,request.Token);
            }
            // Serialize long messages and resolve the provider off the UI thread.
            var notebook=ActiveBook;
            string notes=search==null || search.Offer?notebook.Context(profile.Contact!=null):"";
            var usage=new PromptUsage();
            var memory=profile.UseMemoryTools && (search==null || search.Offer)
                ?new MemoryTools(notebook,question,TaskScheduler.FromCurrentSynchronizationContext(),
                     ()=>operation==request && book==notebook && !dirty,RefreshNotes)
                :null;
            if(memory!=null && dailyOptions.tools && notebook==book && MemoryTools.DeskIntent(question))
                memory.SuggestAction=act=>{deskProposal=new {id=Guid.NewGuid().ToString("N"),action=act};};
            string continuation=null;
            // Capture the per-turn list, so a cancelled stream cannot mark
            // the following reply. Polls always carry the full small list.
            var cues=eyes;
            Action<string> mark=null;
            if(cues!=null)mark=mood=>{
                if(queue!=null)queue.Emotion=mood;
                lock(buffer)if(cues.Count<3)cues.Add(new {at=buffer.Length,mood=mood});
            };
            string answer=await Task.Run(()=>Provider.Chat(profile,context,question,part=>{
                if(buffer.Length==0 && !String.IsNullOrWhiteSpace(part))VoiceDesk.First=(int)timer.ElapsedMilliseconds;
                lock(buffer) buffer.Append(part);
                if(queue!=null)queue.Feed(part);
            },request.Token,search,notes,transport:chatTransport,memory:memory,usage:usage,
              keepContinuation:value=>continuation=value,expression:mark),request.Token);
            if(operation!=request)return;
            modelResult="上次已回复";if(search!=null && (!search.Offer || search.Invoked))webResult=search.DisplayStatus(true)=="failed"?"上次失败":search.DisplayStatus(true)=="partial"?"部分完成":"已返回";
            if(notebook==book)ShowUsage(usage);
            completed=true;
            try {
                if(memory==null || memory.Call==null || !memory.PrivateTurn)notebook.RememberRound(question,answer,continuation);
                if(notebook==book)UpdateMemoryInfo();
            }
            catch(UserError ex){problem=ex.Message;}
            if(queue!=null) {
                queue.Finish();
                phase="synthesis";
                await queue.Completion;
                if(operation==request && !mutedTurn){
                    speechResult=queue.Error==null?"上次朗读完成":"上次合成或播放失败";
                    if(queue.Error!=null)problem="文字已保留。"+queue.Error;
                    else lastCue=queue.Current;
                }
            }
        } catch(Exception ex) {if(operation==request){modelResult="上次未完成";if(search!=null && (!search.Offer || search.Invoked))webResult="未完成";problem=Explain(ex);}}
        finally {
            if(queue!=null)queue.Dispose();
            if(operation==request){ResumeSpeech();operation=null;output=null;phase="idle";}VoiceDesk.Flush();
            request.Dispose();
        }
    }
    private void FinishRecording()
    {
        var current=capture;capture=null;tray.Text=Text;
        phase="idle";
        byte[] wave;
        using(current)wave=current.Finish();
        TranscribeRecording(wave);
    }
    private async void TranscribeRecording(byte[] wave)
    {
        var request=operation=new CancellationTokenSource();
        try {
            phase="transcribing";
            var profile=settings;
            var text=await Task.Run(()=>Provider.Transcribe(profile,wave,request.Token),request.Token);
            if(request==operation){asrResult="转写成功";ConfirmInput(text,false);inputSource="voice";}
        } catch(Exception ex) {if(request==operation){asrResult="上次转写未完成";problem=Explain(ex);}}
        finally {
            if(wave!=null)Array.Clear(wave,0,wave.Length);
            if(request==operation){operation=null;phase="idle";}
            request.Dispose();
        }
    }
}
