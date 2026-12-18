using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class FairyInput
{
    private readonly Panel autoVoicePage=new Panel();
    private readonly TextBox callerApi=new TextBox(),callerKey=new TextBox(),callerModel=new TextBox(),autoWords=new TextBox();
    private Label autoState,sourceInfo,referenceInfo;
    private Tool useOriginal;
    private bool refreshingVoice;
    private string displayedKey="",recognizedText="";
    private CancellationTokenSource backgroundVoice;
    // A preview can use a newly picked file before Save. Keep its result in
    // this editor only, so Undo cannot leave a voice in the saved cache.
    private readonly System.Collections.Generic.Dictionary<string,CallerVoice.Prepared> previewVoices=
        new System.Collections.Generic.Dictionary<string,CallerVoice.Prepared>();
    private CallerVoice.Prepared SelectedVoice(PhoneContact c)
    {
        CallerVoice.Prepared plan;
        if(previewVoices.TryGetValue(c.SpeakerKey,out plan) && plan.Key==CallerVoice.Key(c))return plan;
        return CallerVoice.Read(store,c);
    }
    private void SavePreviewVoices(Settings next)
    {
        foreach(var person in next.Contacts){
            CallerVoice.Prepared staged;
            if(person.LocalVoice && previewVoices.TryGetValue(person.SpeakerKey,out staged) && staged.Key==CallerVoice.Key(person))
                CallerVoice.SavePreview(person.Profile(next),staged);
        }
        previewVoices.Clear();
    }

    // The per-caller editor shares service credentials with the normal speech
    // page. Editing it must not change Fairy's selection or default voice ID.
    private void SharedSpeechField(TextBox primary,TextBox mirror)
    {
        primary.TextChanged+=(s,e)=>{if(mirror.Text!=primary.Text)mirror.Text=primary.Text;};
        mirror.TextChanged+=(s,e)=>{if(!loading && mirror.Text!=primary.Text)primary.Text=mirror.Text;};
    }
    private void BuildCallerAudio()
    {
        Entry(voiceIdPage,"角色音色 ID",personVoiceId,0,0,253,"当前角色的 voice 值");
        personVoiceId.MaxLength=160;
        Entry(voiceIdPage,"语音模型  ·  共用",callerModel,267,0,261,"模型 ID");
        Entry(voiceIdPage,"服务地址  ·  共用",callerApi,0,78,277,"https://example.org/v1");
        Entry(voiceIdPage,"语音密钥  ·  共用",callerKey,291,78,237,"免密服务可留空",true);
        SharedSpeechField(speechUrl,callerApi);SharedSpeechField(speechKey,callerKey);SharedSpeechField(speechModel,callerModel);
        Help(voiceIdPage,"地址、模型和密钥与「朗读」共用。拨号时自动切到该角色的音色。",156);
        Help(voiceIdPage,"修改地址会清空共用密钥。试听会发送接听语，可能计费。",184);

        referenceInfo=LabelAt(refPage,"",0,185,388,27,9.2f,muted);
        ActionAt(refPage,"安装目录",Mark.None,Style.Ghost,400,181,128,34).Click+=(s,e)=>ChooseVoiceRoot();
        personWave.TextChanged+=(s,e)=>{
            if(fillingPerson)return;
            personTranscript.Clear();ShowVoiceDetails();
        };
        autoState=LabelAt(autoVoicePage,"",0,0,380,30,10.6f,accent,true);
        ActionAt(autoVoicePage,"安装目录",Mark.None,Style.Ghost,400,0,128,32).Click+=(s,e)=>ChooseVoiceRoot();
        sourceInfo=LabelAt(autoVoicePage,"",0,34,522,24,9.4f,muted);
        LabelAt(autoVoicePage,"自动识别的台词   ·   可直接校正",0,64,528,23,10,ink,true);
        MultiEntry(autoVoicePage,autoWords,"自动识别的台词",92,78,1000,"开启实时通话并保存，或点试听，自动识别选中片段。");
        Help(autoVoicePage,"仅使用当前角色的原声。请选择有权使用的单人录音。",182);
        autoWords.TextChanged+=(s,e)=>{
            if(refreshingVoice || fillingPerson || selectedPerson<0 || displayedKey=="")return;
            var c=entries[selectedPerson];
            var value=autoWords.Text.Trim();
            c.Correction=value==recognizedText?"":value;
            c.CorrectionKey=c.Correction==""?"":displayedKey;
            Changed(s,e);
        };
        cosyRoot.TextChanged+=(s,e)=>{if(!loading)ShowVoiceDetails();};
    }
    private void ChooseVoiceRoot()
    {
        using(var pick=new FolderBrowserDialog{Description="选择可信的 CosyVoice3 安装目录，扩展将运行其中的 Python。",
            SelectedPath=cosyRoot.Text,ShowNewFolderButton=false}){
            if(pick.ShowDialog(this)==DialogResult.OK)cosyRoot.Text=pick.SelectedPath;
        }
    }
    private void ShowVoiceDetails(CallerVoice.Prepared ready=null)
    {
        if(loading || fillingPerson || selectedPerson<0 || contactSound.SelectedIndex<0)return;
        var person=entries[selectedPerson].Copy();
        person.Voice=sounds[contactSound.SelectedIndex];
        if(!person.LocalVoice)return;
        person.Wave=personWave.Text.Trim();person.Transcript=personTranscript.Text.Trim();
        bool root=cosyRoot.Text.Trim()!="";
        var plan=ready??SelectedVoice(person);
        if(plan!=null && plan.Key!=CallerVoice.Key(person))plan=null;
        referenceInfo.AutoEllipsis=sourceInfo.AutoEllipsis=true;
        referenceInfo.Text=!root?"请选择本机 CosyVoice3 安装目录":plan!=null && person.NeedsAnalysis?
            "识别结果   "+plan.Text:person.NeedsAnalysis?"自动选段和识别均在本机完成。":"使用整段参考音和手填台词。";
        tips.SetToolTip(referenceInfo,referenceInfo.Text);
        if(person.Voice!="auto")return;
        int n=person.Recordings.Length;
        autoState.Text=n==0?"请先在「原声」页导入录音":!root?"请选择本机 CosyVoice3 安装目录":
            plan!=null?"音色已就绪   ·   CosyVoice3":backgroundVoice!=null?"正在本机识别台词…":"自动选段   ·   "+n+" 段原声";
        sourceInfo.Text=plan==null?"保存后自动准备，通话时按角色切换。录音不上传。":
            (plan.Frames/(double)plan.Rate).ToString("0.0")+" 秒   ·   "+Path.GetFileName(person.Recordings[plan.Index]);
        tips.SetToolTip(sourceInfo,sourceInfo.Text);
        refreshingVoice=true;
        displayedKey=plan==null?"":plan.Key;recognizedText=plan==null?"":plan.Text;
        autoWords.ReadOnly=plan==null;
        autoWords.Text=plan==null?"":plan.Prompt(person);
        refreshingVoice=false;
    }
    private void StopPreparingVoices()
    {
        StopGreetingPreparation();
        var old=backgroundVoice;backgroundVoice=null;
        if(old!=null)old.Cancel();
    }
    private CancellationTokenSource greetingPreparation;
    private bool welcomesChecked;
    private void StopGreetingPreparation()
    {
        var old=greetingPreparation;greetingPreparation=null;welcomesChecked=false;
        if(old!=null)old.Cancel();
    }
    // Only use an already awake Fairy GPU worker. Do not launch GPU inference
    // from startup, a settings save, an API preset or an original-only contact.
    private async void PrepareGreetingsOnWake()
    {
        if(greetingPreparation!=null || welcomesChecked || settings.Mode!=OutputMode.CosyVoice3 ||
           !Array.Exists(settings.Contacts,c=>c.Live && c.LocalVoice))return;
        var profile=settings;
        var req=greetingPreparation=new CancellationTokenSource();
        try{
            while(CosyVoice.Preparing || backgroundVoice!=null)await Task.Delay(200,req.Token);
            foreach(var c in profile.Contacts){
                if(!c.Live || !c.LocalVoice)continue;
                if(req.IsCancellationRequested || IsDisposed || dirty || Busy || callProfile!=null ||
                    previewRequest!=null || !CosyVoice.ReadyFor(profile.CosyVoiceRoot))return;
                var voice=c.Profile(profile);
                try{
                    await Task.Run(()=>CosyVoice.Speak(voice,c.Greeting,req.Token,true),req.Token);
                }catch(OperationCanceledException){return;}
                catch(Exception){ /* Report a missing reference only to its caller. */ }
            }
            if(!req.IsCancellationRequested)welcomesChecked=true;
        }catch(OperationCanceledException){}
        finally{
            if(greetingPreparation==req)greetingPreparation=null;
            req.Dispose();
        }
    }
    // Prepare only after an explicit save. Never start CUDA, paid synthesis,
    // background transcription or a microphone on login.
    private async void PrepareLocalVoices(Settings profile)
    {
        StopPreparingVoices();
        var list=profile.Contacts.Where(c=>c.Live && c.NeedsAnalysis &&
            CallerVoice.Read(store,c)==null).OrderByDescending(c=>c.Id==entries[selectedPerson].Id).ToArray();
        if(list.Length==0){ShowVoiceDetails();return;}
        var req=backgroundVoice=new CancellationTokenSource();
        string failure=null;
        try{
            foreach(var person in list){
                if(req.IsCancellationRequested || IsDisposed)return;
                if(!dirty && page==6)SetStatus("正在准备 "+person.Name+" 的音色");
                if(!dirty)ShowVoiceDetails();
                try{
                    var voice=person.Profile(profile);
                    var plan=await Task.Run(()=>CallerVoice.Prepare(voice,req.Token),req.Token);
                    if(req.IsCancellationRequested || IsDisposed)return;
                    if(!dirty && entries[selectedPerson].Id==person.Id)ShowVoiceDetails(plan);
                }catch(OperationCanceledException){return;}
                catch(Exception ex){failure=person.Name+" · "+Explain(ex);}
            }
        }finally{
            if(backgroundVoice==req){
                backgroundVoice=null;
                if(!IsDisposed && !dirty){
                    ShowVoiceDetails();
                    if(page==6)SetStatus(failure??"设置已保存，音色已就绪",failure!=null);
                }
            }
            req.Dispose();
        }
    }
}
