using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class FairyInput
{
    private Settings callProfile;
    private string recordingText;
    private readonly System.Collections.Generic.Dictionary<string,int> pickups=new System.Collections.Generic.Dictionary<string,int>();
    private MemoryBook callBook;
    private readonly System.Collections.Generic.Dictionary<string,int> nextRecording=new System.Collections.Generic.Dictionary<string,int>();
    private bool OriginalCall {get{return callProfile!=null && !callProfile.Contact.Live;}}
    private MemoryBook ActiveBook { get {return callBook??book;} }
    private Settings ActiveProfile {get{return callProfile??settings;}}
    private void EndCall(){callProfile=null;callBook=null;recordingText=null;}
    private object PublicContact(PhoneContact c)
    {
        return new {id=c.SpeakerKey,name=c.DisplayName,aliases=c.Names().Take(12).ToArray(),live=c.Live,paid=c.Live && (c.Voice=="api" || (c.IsFish && c.Voice!="fish-local")),audio=c.Live?c.Voice!="text":c.Recordings.Length>0};
    }
    private object[] PhoneList()
    {
        return PhoneContact.DirectoryEntries(settings.Contacts).Select(PublicContact).ToArray();
    }
    private void CheckRecipient(WallCommand cmd)
    {
        if((cmd.recipient??"")!=(callProfile==null?"":callProfile.Contact.SpeakerKey))
            throw new UserError("通话对象已改变，消息没有发出。");
    }
    private bool HandleCallCommand(WallCommand cmd,string text)
    {
        CheckRecipient(cmd);
        if(!cmd.calls && callProfile==null)return false;
        if(callProfile!=null && PhoneContact.HangUp(text)){
            EndCall();reply.Append("通话已结束。");localCommand=completed=true;phase="idle";return true;
        }
        var person=String.IsNullOrEmpty(cmd.dial)?PhoneContact.Dial(settings.Contacts,text):
            PhoneContact.DirectoryEntries(settings.Contacts).FirstOrDefault(c=>c.SpeakerKey==cmd.dial);
        if(person==null){
            if(!String.IsNullOrEmpty(cmd.dial))throw new UserError("通讯录已更新，请重新选择联系人。");
            return false;
        }
        if(callProfile!=null)throw new UserError("请先挂断当前通话。");
        if(!person.Live){
            if(person.Recordings.Length==0)
                throw new UserError("请在扩展的「通讯录 → 原声」为"+person.Name+"添加游戏录音。");
            if(cmd.quiet)throw new UserError("请先取消静音再拨打原声电话。");
            callProfile=settings.ForContact(person);
            callProfile.Mode=OutputMode.Silent;
            eyes=null;localCommand=true;
            PlayRecording(person);
            return true;
        }
        settings.ValidateChat();
        int times;pickups.TryGetValue(person.SpeakerKey,out times);
        var selected=person.Copy();
        var timeline=ProfileBook(person);times=Math.Max(times,timeline.Timeline.Visits);
        selected.Greeting=timeline.Opening(person.PickUp(times));
        var profile=selected.Profile(settings);
        pickups[person.SpeakerKey]=times+1;
        callBook=timeline;
        callProfile=profile;
        eyes=null;localCommand=true;
        AnswerPhone(profile,cmd.quiet);
        return true;
    }
    // Original audio is local-only, even if a model and a paid TTS voice
    // have previously been configured for the same person.
    private async void PlayRecording(PhoneContact person)
    {
        var req=operation=new CancellationTokenSource();
        phase="dialing";mutedTurn=false;
        int index;nextRecording.TryGetValue(person.SpeakerKey,out index);
        index%=person.Recordings.Length;
        try{
            var load=Task.Run(()=>PhoneContact.Recording(person.Recordings[index]),req.Token);
            await Task.WhenAll(load,Task.Delay(720,req.Token));
            if(operation!=req)return;
            var clip=await load;
            var parent=System.IO.Path.GetDirectoryName(person.Recordings[index]);
            if(person.BuiltIn && System.IO.Path.GetFileName(parent)=="原声")
                recordingText=PhoneContact.CompanionText(person.Recordings[index]);
            phase="original";
            await Task.Run(()=>Playback.Play(clip,req.Token,frames=>{}),req.Token);
            if(operation!=req)return;
            nextRecording[person.SpeakerKey]=(index+1)%person.Recordings.Length;
            reply.Append("通话已结束。");completed=true;
        }catch(Exception ex){if(operation==req)problem=Explain(ex);}
        finally{
            if(operation==req){operation=null;phase="idle";EndCall();}
            req.Dispose();
        }
    }
    // No chat request on dial. A saved greeting is spoken in the recipient's
    // selected voice. Hang-up and re-pairing cancel both the wait and audio.
    private async void AnswerPhone(Settings profile,bool quiet)
    {
        var req=operation=new CancellationTokenSource();
        mutedTurn=quiet;phase="dialing";
        SpeechQueue queue=null;
        try{
            if(!quiet && profile.Mode!=OutputMode.Silent)queue=output=new SpeechQueue(profile,req.Token,opening:true);
            await Task.Delay(720,req.Token);
            if(operation!=req || callProfile!=profile)return;
            callBook.Connect();
            string greeting=profile.Contact.Greeting;
            reply.Append(greeting);completed=true;phase="synthesis";
            if(queue!=null){
                if(!mutedTurn)queue.Feed(greeting);
                queue.Finish();await queue.Completion;
                if(operation==req && !mutedTurn){
                    if(queue.Error!=null)problem="已保留接听字幕。"+queue.Error;
                    else lastCue=queue.Current;
                }
            }
        }catch(Exception ex){if(operation==req)problem=Explain(ex);}
        finally{
            if(queue!=null)queue.Dispose();
            if(operation==req){operation=null;output=null;phase="idle";}
            req.Dispose();
        }
    }
}
