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
    public string session {get;set;}
    public string generation {get;set;}
    public int seq {get;set;}
    public string text {get;set;}
    public bool search {get;set;}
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
    }
    private async void Preview()
    {
        if(previewRequest!=null){StopPreview();SetStatus("试听已停止");return;}
        if(Busy){SetStatus("请先结束壁纸中的当前操作",true);return;}
        var profile=ReadSettings();
        var request=previewRequest=new CancellationTokenSource();
        try {
            profile.ValidateSpeech();
            SetStatus(profile.Mode==OutputMode.CosyVoice3?"正在用 CosyVoice3 合成试听语音…":"正在试听");
            preview.Text="停止试听";
            using(var queue=new SpeechQueue(profile,request.Token)) {
                queue.Feed("你好，主人，工作间的语音系统已就绪。");queue.Finish();
                await queue.Completion;
                if(previewRequest==request)SetStatus(queue.Error??"试听完成",queue.Error!=null);
            }
        } catch(Exception ex) {if(previewRequest==request)SetStatus(Explain(ex),true);}
        finally {if(previewRequest==request){previewRequest=null;preview.Text="试听";}request.Dispose();}
    }
    private bool Busy {get{return operation!=null||capture!=null;}}
    private void CancelAll()
    {
        StopPreview();
        if(ime!=null)ime.Dismiss();
        if(capture!=null){capture.Dispose();capture=null;tray.Text=Text;}
        var old=operation;operation=null;output=null;
        if(old!=null)old.Cancel();
        phase="idle";problem="";lastCue=null;web=null;localCommand=false;
    }
    private void NewContext()
    {
        CancelAll();committed=null;completed=false;lastSend=0;reply=new StringBuilder();
        generation=Guid.NewGuid().ToString("N");
    }
    private void ResetWeb()
    {
        NewContext();peer=null;
    }
    private void SetVoiceAwake(bool awake)
    {
        releaseVoiceWhenIdle=!awake;
        if(!awake){ReleaseVoiceIfIdle();return;}
        if(!dirty && settings.PrewarmCosy && previewRequest==null && output==null)
            CosyVoice.Prepare(settings);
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
        ReleaseVoiceIfIdle();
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
    private string ProcessWeb(WallCommand cmd)
    {
        if(!endpoint.IsCurrent(cmd.pair) || IsDisposed || cmd.seq<=0)return null;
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
            peer=cmd.session;sequence=0;lastSend=0;editId=0;committed=null;completed=false;reply=new StringBuilder();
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
                case "close":case "clear":
                    CancelAll();committed=null;completed=false;reply=new StringBuilder();
                    if(cmd.op=="clear"){book.ClearRecent();UpdateMemoryInfo();}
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
                    completed=false;reply=new StringBuilder();lastCue=null;web=null;localCommand=false;
                    if(dirty)throw new UserError("请先保存或撤销扩展中的设置更改。");
                    if(ime!=null)ime.Dismiss();
                    StopPreview();StartModel(cmd);break;
                case "stop":CancelAll();break;
                case "mute":
                    if(cmd.quiet && output!=null) {
                        mutedTurn=true;output.Stop();lastCue=null;
                        if(operation!=null)phase="reply";
                    }
                    if(!cmd.once)SetVoiceAwake(!cmd.quiet);
                    break;
                case "record":
                    if(!settings.UseMicrophone || Busy || dirty)throw new UserError("请先启用并保存语音输入设置。");
                    if(ime!=null)ime.Commit();
                    StopPreview();capture=new Microphone();recordingAt=DateTime.UtcNow;
                    tray.Text="Fairy · 正在录音";phase="recording";break;
                case "release":
                    if(capture!=null)FinishRecording();
                    break;
                default:return null;
            }
        } catch(Exception ex) {problem=Explain(ex);}
        string delta;var buffer=reply;
        lock(buffer) {
            int start=Math.Max(0,Math.Min(buffer.Length,cmd.offset));
            delta=buffer.ToString(start,buffer.Length-start);
        }
        // Current changes only after the device reaches audible samples.
        // A prepared future clip must never advance the wallpaper.
        var cue=mutedTurn?null:output==null?lastCue:output.Current;
        bool waiting=output!=null && !mutedTurn && output.Error==null;
        object speech=cue!=null?cue.Snapshot():waiting?(object)new {id=0,
            warming=settings.Mode==OutputMode.CosyVoice3 && CosyVoice.Preparing}:null;
        if(ime!=null)ime.Poll(Visible && ContainsFocus,ConfirmInput);
        bool editing=ime!=null && ime.Editing;
        string packet=serializer.Serialize(new {
            phase=cue!=null && !cue.Finished?"speaking":phase,delta=delta,done=completed,error=problem,
            speech=speech,spoken=cue==null?"":cue.Text,
            ready=settings.Model!=""&&!dirty,tts=settings.Mode!=OutputMode.Silent,
            mic=settings.UseMicrophone && !dirty,captions=true,
            generation=generation,editing=editing,edit=editId,sendSeq=lastSend,
            rows=editing?ime.Rows:1,chars=editing?ime.Length:0,
            memory=true,recent=book.Count,command=localCommand,webAvailable=WebSearch.Supported(settings),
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
        string response=book.Command(text);
        if(response!=null){
            RefreshNotes();localCommand=true;reply.Append(response);completed=true;phase="idle";return;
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
        var buffer=reply;phase="thinking";mutedTurn=quiet;
        SpeechQueue queue=null;
        try {
            if(!quiet && profile.Mode!=OutputMode.Silent) {
                queue=output=new SpeechQueue(profile,request.Token);
            }
            // Serialize long messages and resolve the provider off the UI thread.
            string notes=search==null || search.Offer?book.Notes:"";
            var notebook=book;
            var usage=new PromptUsage();
            var memory=profile.UseMemoryTools && (search==null || search.Offer)
                ?new MemoryTools(notebook,question,TaskScheduler.FromCurrentSynchronizationContext(),
                     ()=>operation==request && book==notebook && !dirty,RefreshNotes)
                :null;
            string continuation=null;
            string answer=await Task.Run(()=>Provider.Chat(profile,context,question,part=>{
                lock(buffer) buffer.Append(part);
                if(queue!=null)queue.Feed(part);
            },request.Token,search,notes,transport:chatTransport,memory:memory,usage:usage,
              keepContinuation:value=>continuation=value),request.Token);
            if(operation!=request)return;
            if(notebook==book)ShowUsage(usage);
            completed=true;
            try {
                if(memory==null || memory.Call==null || !memory.PrivateTurn)book.RememberRound(question,answer,continuation);
                UpdateMemoryInfo();
            }
            catch(UserError ex){problem=ex.Message;}
            if(queue!=null) {
                queue.Finish();
                phase="synthesis";
                await queue.Completion;
                if(operation==request && !mutedTurn){
                    if(queue.Error!=null)problem="文字已保留。"+queue.Error;
                    else lastCue=queue.Current;
                }
            }
        } catch(Exception ex) {if(operation==request)problem=Explain(ex);}
        finally {
            if(queue!=null)queue.Dispose();
            if(operation==request){operation=null;output=null;phase="idle";}
            request.Dispose();
        }
    }
    private async void FinishRecording()
    {
        var current=capture;capture=null;tray.Text=Text;
        byte[] wave=null;
        var request=operation=new CancellationTokenSource();
        try {
            using(current)wave=current.Finish();
            phase="transcribing";
            var profile=settings;
            var text=await Task.Run(()=>Provider.Transcribe(profile,wave,request.Token),request.Token);
            if(request==operation){ConfirmInput(text,false);inputSource="voice";}
        } catch(Exception ex) {if(request==operation)problem=Explain(ex);}
        finally {
            if(wave!=null)Array.Clear(wave,0,wave.Length);
            if(request==operation){operation=null;phase="idle";}
            request.Dispose();
        }
    }
}
