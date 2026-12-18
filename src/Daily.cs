using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.RegularExpressions;

internal sealed partial class FairyInput {
    internal sealed class Options {
        public bool economy=false,emotion=true,candidates=false,tools=true;
    }
    private Options dailyOptions=new Options();
    private string ChoicesFile {get{return Path.Combine(store.Folder,"daily.dat");}}
    private void SetupDaily(){
        VoiceDesk.Load(store.Folder);
        try{dailyOptions=SettingsStore.ReadProtected<Options>(ChoicesFile);}catch{dailyOptions=new Options();}
        ApplyChoices();
    }
    private void ApplyChoices(){
        VoiceDesk.Economy=dailyOptions.economy;
        VoiceDesk.Emotion=dailyOptions.emotion;
        MemoryBook.Suggest=dailyOptions.candidates;
    }
    private string barge="",alternate="",modelResult="等待请求",asrResult="等待使用",webResult="等待使用",speechResult="等待使用";
    private CancellationTokenSource alternative;
    private DateTime interruptedAt,checkedAt,lastDesk,lastWall;
    private int lastDevices;
    private string WallHealth(WallCommand cmd){
        if(cmd.action=="wallReady" && cmd.text=="0.6.0" && cmd.gain==6){
            lastWall=DateTime.UtcNow;lastDevices=cmd.gain;
        }
        return serializer.Serialize(new {version="0.6.0",devices=lastDevices,
            rendererSeen=lastWall!=DateTime.MinValue,online=(DateTime.UtcNow-lastWall).TotalSeconds<55,
            paired=linked,service=serviceReady,dirty=dirty});
    }
    private object deskProposal;
    
    private void DailyTick(){
        var now=DateTime.UtcNow;
        if((now-checkedAt).TotalSeconds>30){
            checkedAt=now;VoiceDesk.Flush();
            if(book!=null && !dirty && loadedNotes!=book.Notes)RefreshNotes();
        }
        if(barge!="" && ((now-interruptedAt).TotalSeconds>(barge=="recording"?29:90) || mutedTurn || output==null))ResumeSpeech();
        if(mailPlay!=null && (now-lastDesk).TotalSeconds>12)StopMail();
    }
    private bool PauseForInterruption(){
        if(barge!=""||output==null || output.Current==null || output.Current.Finished || !settings.UseMicrophone || dirty || OriginalCall || mutedTurn)return false;
        output.Paused=true;barge="recording";alternate="";
        interruptedAt=recordingAt=DateTime.UtcNow;
        return true;
    }
    private void BeginInterruption(){
        if(!PauseForInterruption())return;
        try{capture=new Microphone();tray.Text="Fairy · 插话录音中";}
        catch{ResumeSpeech();throw;}
    }
    private void ResumeSpeech(){
        if(barge!="" && capture!=null){capture.Dispose();capture=null;tray.Text=Text;}
        if(alternative!=null){alternative.Cancel();alternative=null;}
        barge="";alternate="";if(output!=null)output.Paused=false;
    }
    private void FinishInterruption(){
        if(barge!="recording" || capture==null)return;
        tray.Text=Text;var mic=capture;capture=null;
        try{using(mic)TranscribeInterruption(mic.Finish());}
        catch{ResumeSpeech();throw;}
    }
    private async void TranscribeInterruption(byte[] wave){
        if(barge!="recording"){Array.Clear(wave,0,wave.Length);return;}
        var r=alternative=new CancellationTokenSource();
        barge="transcribing";
        try{
            var profile=settings;
            var text=await Task.Run(()=>Provider.Transcribe(profile,wave,r.Token),r.Token);
            if(alternative!=r)return;
            if(String.IsNullOrWhiteSpace(text))throw new UserError("没有识别到语音。");
            alternate=text;barge="confirm";interruptedAt=DateTime.UtcNow;asrResult="转写成功";
        }catch(Exception e){
            if(alternative==r){asrResult="上次转写未完成";problem=Explain(e);ResumeSpeech();}
        }finally{
            if(wave!=null)Array.Clear(wave,0,wave.Length);
            if(alternative==r)alternative=null;r.Dispose();
        }
    }
    private void EndDaily(){
        ResumeSpeech();StopMail();VoiceDesk.Flush();
        if(cacheWork!=null)cacheWork.Cancel();
        if(library!=null)library.Dispose();
    }
    private void ClearDaily(){
        StopMail();
        foreach(var file in Directory.GetFiles(store.Folder,"*.dat",SearchOption.TopDirectoryOnly)){
            if(Regex.IsMatch(Path.GetFileName(file),@"\A(?:daily|voicemail|activity|phrase-[\w-]+|mail-[a-f0-9]{32})\.dat\z"))File.Delete(file);
        }
        dailyOptions=new Options();ApplyChoices();VoiceDesk.Load(store.Folder);
    }
}

internal sealed partial class MemoryTools {
    private const string Desk="suggest_desk_action";
    private static readonly string[] Actions={"focus","music","sleep","away","daily","stream","immersive","prev","next","playpause","quieter","louder","agenda","inbox"};
    internal Action<string> SuggestAction;
    internal bool CanSuggest {get{return SuggestAction!=null&&!PrivateTurn;}}
    internal static bool DeskIntent(string text){
        return text.Length<180 && Regex.IsMatch(text,@"模式|工作|学习|专心|专注|休息|睡觉|熬夜|睡了|晚安|安静|音乐|播放|下一首|上一首|换歌|声音|音量|待办|提醒|留言|找我|离开|直播|屏幕|沉浸|别打扰") &&
            !Regex.IsMatch(text,@"https?://|搜索|联网|查询网页|请勿|不要|别[切打关放]|举例|假设");
    }
    internal static object DeskDefinition(){
        return new {type="function",function=new{name=Desk,description="仅当用户想操作工作台时，提议一个动作，由用户在壁纸确认。不要声称已执行。focus 专注一小时，stream 直播，daily 恢复，quieter 降低朗读音量。",parameters=new{type="object",properties=new{action=new{type="string",@enum=Actions}},required=new[]{"action"},additionalProperties=false}}};
    }
    private string proposed;
    private void ValidateAction(Dictionary<string,object> data){
        object item;
        if(!CanSuggest || data.Count!=1 || !data.TryGetValue("action",out item)||!Actions.Contains(item as string))throw new UserError("无法核对这项工作台操作。");
        proposed=(string)item;
    }
}
