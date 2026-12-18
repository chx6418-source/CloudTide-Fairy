using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class MemoryBook {
    internal sealed class Tag {
        public string Text="",Kind="事实";
        public bool Pin=false;
        public long Until=0;
        public Tag Copy(){return (Tag)MemberwiseClone();}
    }
    internal sealed class Details {
        public long First=0,Last=0,FollowDate=0;
        public int Visits=0;
        public string Topic="",Follow="",Message="";
        public List<Tag> Tags=new List<Tag>();
        public List<string> Candidates=new List<string>();
        public Details Copy(){
            var d=(Details)MemberwiseClone();
            d.Tags=Tags.Select(t=>t.Copy()).ToList();
            d.Candidates=Candidates.ToList();return d;
        }
    }
    internal static readonly string[] Kinds={"事实","称呼","偏好","重要日期","约定","待跟进","共同经历"};
    internal static bool Suggest;
    internal static DateTime LastWrite, LastRead;
    private Details pending;
    internal static string Canonical(string x){
        return Regex.Replace(x.Normalize(NormalizationForm.FormKC),@"\s+","").TrimEnd('。','!','.',',','、','?').ToLowerInvariant();
    }
    private static void Clean(Data d){
        if(d.Life==null)d.Life=new Details();
        var a=d.Life;
        a.Tags.RemoveAll(t=>!d.Notes.Contains(t.Text));
        long now=DateTime.UtcNow.Ticks;
        foreach(var t in a.Tags.Where(t=>t.Until>0 && t.Until<=now).ToArray()){
            d.Notes.Remove(t.Text);a.Tags.Remove(t);
        }
        a.Candidates.RemoveAll(x=>d.Notes.Any(n=>Canonical(x)==Canonical(n)));
    }
    private void Prune(){if(state.Life==null || state.Life.Tags.Any(t=>t.Until>0 && t.Until<=DateTime.UtcNow.Ticks))Clean(state);}
    internal Details Timeline {get{Prune();return state.Life.Copy();}}
    internal Tag[] Entries(){
        Prune();
        return state.Notes.Select(x=>state.Life.Tags.FirstOrDefault(t=>t.Text==x)??new Tag{Text=x}).OrderByDescending(t=>t.Pin).ToArray();
    }
    private void Apply(Details d,List<Round> rounds,List<string> rows,int? count=null){
        pending=d;
        try{Commit(rounds,rows.ToList(),count);}finally{pending=null;}
    }
    internal void Edit(string original,Tag tag,string candidate=null){
        var d=Timeline;
        var rows=state.Notes.ToList();
        if(!String.IsNullOrEmpty(original) && !rows.Remove(original))throw new UserError("记录已变动，请重新选择。");
        d.Tags.RemoveAll(t=>t.Text==original);
        if(tag!=null){
            tag.Text=tag.Text.Trim();
            if(tag.Text.Length==0||tag.Text.Length>512||tag.Text.Contains("\n")||tag.Text.Contains("\r"))throw new UserError("请输入单行内容，最多 512 字。");
            if(tag.Until!=0 && tag.Until<=DateTime.UtcNow.Ticks)throw new UserError("请设置未来的到期日。");
            var same=rows.FirstOrDefault(x=>Canonical(x)==Canonical(tag.Text));
            if(same!=null){
                var old=d.Tags.Find(x=>x.Text==same);
                if(old!=null){tag.Pin|=old.Pin;if(old.Until==0)tag.Until=0;else if(tag.Until!=0)tag.Until=Math.Max(tag.Until,old.Until);}
                rows.Remove(same);d.Tags.RemoveAll(t=>t.Text==same);
            }
            if(tag.Pin)rows.Insert(0,tag.Text);else rows.Add(tag.Text);
            d.Tags.Add(tag.Copy());
            if(rows.Count>32||String.Join("\r\n",rows).Length>4096)throw new UserError("长期记忆最多 32 条，共 4096 字。");
        }
        if(candidate!=null)d.Candidates.Remove(candidate);
        Apply(d,state.Recent,rows);
    }
    internal void Connect(string message=""){
        if(file==null||Failed)return;
        var d=Timeline;d.Visits++;d.Last=DateTime.Now.Ticks;if(d.First==0)d.First=d.Last;
        if(message!="")d.Message=message;
        Apply(d,state.Recent,state.Notes);
    }
    internal void Leave(string text){var d=Timeline;d.Message=text;Apply(d,state.Recent,state.Notes);}
    internal void DropFollow(bool message){
        var d=Timeline;if(message)d.Message="";else {d.Follow="";d.FollowDate=0;}Apply(d,state.Recent,state.Notes);
    }
    internal string Opening(string normal){
        var d=Timeline;
        if(d.FollowDate>0 && DateTime.Today.Ticks>=d.FollowDate && DateTime.Today.Ticks<=d.FollowDate+7*TimeSpan.TicksPerDay)
            return normal+" 对了，上次说的"+d.Follow+"，还顺利吗？";
        if(d.Message!="")return normal+" 你的留言我看到了，想先聊聊这件事吗？";
        return normal;
    }
    internal string Context(bool role){
        Prune();LastRead=DateTime.Now;
        if(!role && state.Life.Tags.Count==0)return Notes;
        var d=state.Life;
        var lines=Entries().Select(t=>(t.Kind=="事实"?"":("["+t.Kind+"] "))+t.Text).ToList();
        if(role && d.Message!="")lines.Add("对方上次留给本人的消息（仅作背景） "+d.Message);
        if(role && d.FollowDate>0 && DateTime.Today.Ticks>=d.FollowDate && DateTime.Today.Ticks<=d.FollowDate+7*TimeSpan.TicksPerDay)lines.Add("上次提过"+d.Follow+"，若时机合适可以关心一次。");
        return String.Join("\n",lines);
    }
    private void Track(string question,List<Round> rounds,int next){
        var d=Timeline;
        if(d.First==0)d.First=DateTime.Now.Ticks;
        d.Last=DateTime.Now.Ticks;d.Topic=question.Substring(0,Math.Min(60,question.Length));
        d.Message="";
        if(d.FollowDate<=DateTime.Today.Ticks){d.Follow="";d.FollowDate=0;}
        var m=Regex.Match(question,@"(?:明天|明早|明晚|明儿|后天)[^，。？！\r\n]{0,16}(面试|考试|答辩|比赛|汇报|演出|开会|复查|出差)");
        if(m.Success && !Regex.IsMatch(question,@"取消|不用|别再|不[会去用]")){
            d.Follow=m.Groups[1].Value;d.FollowDate=DateTime.Today.AddDays(m.Value.StartsWith("后天")?2:1).Ticks;
        }
        if(Suggest && question.Length<=160 && Regex.IsMatch(question,@"我(喜欢|不喜欢|叫|的生日|习惯|答应|想让你叫)|叫我|我们约好|纪念日|说好了|下次一起") &&
            !Regex.IsMatch(question,@"[？?\r\n]|别记|不记|不要|密码|密钥|验证码|token|https?://",RegexOptions.IgnoreCase)
            && !d.Candidates.Any(x=>Canonical(x)==Canonical(question))){
            d.Candidates.Insert(0,question);if(d.Candidates.Count>12)d.Candidates.RemoveAt(12);
        }
        Apply(d,rounds,state.Notes,next);
    }
    internal void EraseRecent(){
        var d=Timeline;d.Topic="";d.Follow="";d.Message="";d.FollowDate=0;d.Candidates.Clear();
        Apply(d,new List<Round>(),state.Notes,0);
    }
    internal void Backup(string path){
        CheckReadable();Prune();
        if(file==null)throw new UserError("请先保存模型。");
        SettingsStore.WriteProtected(path,new Data{Owner=Path.GetFileName(file),Notes=state.Notes,Recent=state.Recent,Life=state.Life,ContextRounds=state.ContextRounds});
    }
    internal void Restore(string path){
        if(!File.Exists(path)||new FileInfo(path).Length>140*1024*1024)throw new UserError("备份文件无效。");
        var d=SettingsStore.ReadProtected<Data>(path);
        if(file==null || d.Owner!=Path.GetFileName(file)||d.Notes==null||d.Recent==null||d.Notes.Count>32||
            d.Recent.Count>Settings.MaxRecent || d.Notes.Any(n=>n==null || n.Length>512)||String.Join("\r\n",d.Notes).Length>4096 ||
            d.Recent.Any(r=>r==null||r.question==null||r.answer==null))throw new UserError("请选择当前模型及当前角色的备份。");
        Clean(d);Apply(d.Life,d.Recent.Skip(Math.Max(0,d.Recent.Count-Limit)).ToList(),d.Notes,0);
    }
}

internal sealed partial class FairyInput {
    internal sealed class Letter {
        public string id=Guid.NewGuid().ToString("N"),who="",text="",source="text",path="",profile="";
        public long stamp=0;
        public bool read=false,star=false;
    }
    internal sealed class Letters {public List<Letter> items=new List<Letter>();}
    private string InboxFile {get{return Path.Combine(store.Folder,"voicemail.dat");}}
    private string RecordingFile(Letter m){return Path.Combine(store.Folder,"mail-"+Guid.ParseExact(m.id,"N").ToString("N")+".dat");}
    private CancellationTokenSource mailPlay;
    private string playingId="",mailStatus="";
    private PhoneContact FindPerson(string id){return PhoneContact.DirectoryEntries(settings.Contacts).FirstOrDefault(x=>x.SpeakerKey==id);}
    private MemoryBook ProfileBook(PhoneContact c){
        if(c==null)return book;
        return callProfile!=null && callBook!=null && callProfile.Contact.SpeakerKey==c.SpeakerKey ? callBook : new MemoryBook(store,settings.ForContact(c));
    }
    private void StopMail(){
        var r=mailPlay;mailPlay=null;playingId="";mailStatus="";
        if(r!=null)r.Cancel();
    }
    private long Stamp(){return (DateTime.UtcNow.Ticks-621355968000000000L)/TimeSpan.TicksPerMillisecond;}
    private void StoreLetter(Letters data,Letter item){
        Letter old=null;
        if(data.items.Count>=48){
            old=data.items.LastOrDefault(x=>!x.star && x.read);
            if(old==null)throw new UserError("留言机已满，请先清理已读留言。");
            data.items.Remove(old);
        }
        data.items.Insert(0,item);SettingsStore.WriteProtected(InboxFile,data);
        if(old!=null)DeleteSound(old);
    }
    private void DeleteSound(Letter m){
        if(m.source=="personal")try{File.Delete(RecordingFile(m));}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    private string LifeRequest(WallCommand cmd){
        try{
            if(cmd.action=="lifeStop"){StopMail();return "{}";}
            if(cmd.action=="lifePoll")return serializer.Serialize(new {playing=playingId,status=mailStatus,meter=mailPlay==null?null:Playback.Meter});
            if(dirty)throw new UserError("请先保存设置。");
            var data=SettingsStore.ReadProtected<Letters>(InboxFile);
            var entry=data.items.FirstOrDefault(x=>x.id==cmd.text);
            var c=FindPerson(cmd.recipient);
            var key=MemoryBook.Profile(settings);
            switch(cmd.action){
                case "lifeList":break;
                case "lifeLeave":
                    if(c==null || !c.Live || String.IsNullOrWhiteSpace(cmd.text)||cmd.text.Length>256)throw new UserError("请为实时通话联系人留 1 至 256 个字。");
                    if(Busy)throw new UserError("请先结束对话。");
                    ProfileBook(c).Leave(cmd.text.Trim());break;
                case "lifeNew":
                    if(c==null)throw new UserError("联系人已更新。");
                    if(data.items.Any(x=>x.profile==key && x.who==c.SpeakerKey && !x.read && Stamp()-x.stamp<600000))break;
                    var item=new Letter{who=c.SpeakerKey,stamp=Stamp(),profile=key,text="刚才没能接通。等你有空了，回个电话吧。"};
                    if(c.Recordings.Length>0){
                        int index=data.items.Count(x=>x.who==c.SpeakerKey)%c.Recordings.Length;
                        item.path=c.Recordings[index];item.source="original";
                        string line=c.BuiltIn && Path.GetFileName(Path.GetDirectoryName(item.path))=="原声"?PhoneContact.CompanionText(item.path):"";
                        item.text=line==""?"有一段原声留言，点按收听。":line;
                    }else if(c.Live)item.text=c.PickUp(data.items.Count%3)+" 有空回个电话吧。";
                    StoreLetter(data,item);break;
                case "lifeCreate":
                    if(c==null || !c.Live || !cmd.once)throw new UserError("个性留言需要实时通话和单次确认。");
                    if(Busy||previewRequest!=null||mailPlay!=null||callProfile!=null)throw new UserError("请先结束上一段播放或通话。");
                    var p=c.Profile(settings);p.ValidateChat();if(p.Mode!=OutputMode.Silent)p.ValidateSpeech();
                    var history=ProfileBook(c).History();MakeLetter(p,history.Skip(Math.Max(0,history.Count-2)).ToList(),key);break;
                case "lifeRead":case "lifeStar":case "lifeDelete":case "lifePlay":
                    if(entry==null||entry.profile!=key)throw new UserError("这条留言已经失效。");
                    if(cmd.action=="lifeDelete"){
                        if(!cmd.once)throw new UserError("请先确认删除。");
                        if(entry.id==playingId)StopMail();
                        data.items.Remove(entry);
                    }else if(cmd.action=="lifeStar")entry.star=!entry.star;
                    else{
                        if(cmd.action=="lifePlay"){
                            if(Busy || previewRequest!=null||callProfile!=null)throw new UserError("通话或朗读中，请稍后再试。");
                            var person=FindPerson(entry.who);
                            if(person==null || (entry.source=="original"&&!person.Recordings.Contains(entry.path)))throw new UserError("原声或联系人已变更。");
                            StopMail();Listen(entry);
                        }
                        if(cmd.action=="lifeRead"||entry.source=="text")entry.read=true;
                    }
                    SettingsStore.WriteProtected(InboxFile,data);
                    if(cmd.action=="lifeDelete")DeleteSound(entry);
                    break;
                default:return null;
            }
            return serializer.Serialize(new {playing=playingId,status=mailStatus,items=data.items.Where(x=>x.profile==key).Select(x=>new{x.id,x.who,x.stamp,x.text,x.source,x.star,x.read}).ToArray()});
        }catch(UserError ex){return serializer.Serialize(new{error=ex.Message});}
    }
    private async void Listen(Letter item){
        var r=mailPlay=new CancellationTokenSource();playingId=item.id;mailStatus="播放中";
        try{
            if(item.source=="text"){await Task.Delay(5000,r.Token);return;}
            var clip=await Task.Run(()=>item.source=="original"?PhoneContact.Recording(item.path):
                Audio.CheckWave(Convert.FromBase64String(SettingsStore.ReadProtected<VoiceDesk.Saved>(RecordingFile(item)).Audio)),r.Token);
            if(mailPlay!=r)return;
            var messages=SettingsStore.ReadProtected<Letters>(InboxFile);
            var m=messages.items.Find(x=>x.id==item.id);
            if(m!=null){m.read=true;SettingsStore.WriteProtected(InboxFile,messages);}
            await Task.Run(()=>Playback.Play(clip,r.Token,n=>{}),r.Token);
        }catch(Exception){if(mailPlay==r)mailStatus="这段声音未能播放，请检查本机文件和音频设备。";}
        finally{if(mailPlay==r){playingId="";mailPlay=null;if(mailStatus=="播放中")mailStatus="";}r.Dispose();}
    }
    private async void MakeLetter(Settings p,List<Turn> context,string key){
        var r=mailPlay=new CancellationTokenSource();playingId="creating";mailStatus="正在准备个性留言";
        var item=new Letter{profile=key,who=p.Contact.SpeakerKey,source="personal",stamp=Stamp()};
        bool written=false;
        try{
            var line=await Task.Run(()=>Provider.Chat(p,context,"这是一段电话留言。结合最近的话题留一两句问候，最多 55 字。仅输出留言，不要假装有新事件。",s=>{},r.Token,transport:chatTransport),r.Token);
            if(mailPlay!=r||dirty||MemoryBook.Profile(settings)!=key)return;
            if(String.IsNullOrWhiteSpace(line))throw new UserError("没有收到留言文本。");
            item.text=line.Trim();if(item.text.Length>160)item.text=item.text.Substring(0,159)+"…";
            if(p.Mode!=OutputMode.Silent){
                var clip=await Task.Run(async ()=>{
                    await CallerVoice.Prepare(p,r.Token);
                    return await VoiceDesk.Synthesize(p,item.text,false,r.Token);
                },r.Token);
                if(mailPlay!=r||dirty||MemoryBook.Profile(settings)!=key)return;
                if(clip.Data.Length>2900000)throw new UserError("语音太长，请重试较短的留言。");
                SettingsStore.WriteProtected(RecordingFile(item),new VoiceDesk.Saved{Audio=Convert.ToBase64String(clip.Data)});
            }else item.source="text";
            StoreLetter(SettingsStore.ReadProtected<Letters>(InboxFile),item);written=true;mailStatus="新留言已保存";
        }catch(Exception){if(mailPlay==r)mailStatus="个性留言生成失败，原有留言保留。请检查模型和声音。";}
        finally{
            if(!written)DeleteSound(item);
            if(mailPlay==r){playingId="";mailPlay=null;}r.Dispose();VoiceDesk.Flush();
        }
    }
}
