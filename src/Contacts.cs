using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Stored only inside the user's protected settings. No paths, voice IDs,
// transcripts or character prompts are sent to the wallpaper.
internal sealed class PhoneContact
{
    public string Id="",Name="",Aliases="",Persona="",Greeting="";
    // Missing means a pre-example contact. Explicitly clearing examples persists.
    public string DialogueExamples;
    public int RoleChoice;
    public string Voice="text",VoiceId="",Wave="",Transcript="";
    public string FishVoice="",FishLocalVoice="";
    internal bool IsFish {get{return Voice=="fish-cloud" || Voice=="fish-local";}}
    // Originals are playback only unless this person explicitly uses local auto.
    // Never pass a recording, reference or transcript to a network service.
    public string CorrectionKey="",Correction="";
    internal bool LocalVoice {get{return Voice=="cosy" || Voice=="auto";}}
    internal bool NeedsAnalysis {get{return Voice=="auto" || (Voice=="cosy" && String.IsNullOrWhiteSpace(Transcript));}}
    internal string[] VoiceFiles {get{return Voice=="auto"?Recordings:new[]{Wave};}}
    public bool Live=false;
    public string[] Recordings=new string[0];
    internal bool BuiltIn {get{return !Id.StartsWith("custom-",StringComparison.Ordinal);}}
    internal const int MaxCustom=32;
    private static readonly PhoneContact[] Previous=PreviousDefaults();
    private static readonly HashSet<string> PresetIds=new HashSet<string>(Previous.Select(c=>c.Id));
    internal static bool ValidId(string id)
    {
        return !String.IsNullOrEmpty(id) && (PresetIds.Contains(id) || Regex.IsMatch(id,@"\Acustom-[0-9a-f]{32}\z"));
    }
    // A shared address book entry has three possible speakers. Keep dormant
    // slots in the protected settings, never in a wallpaper response.
    public sealed class Slot {
        public string Voice="text",VoiceId="",Wave="",Transcript="",FishVoice="",FishLocalVoice="";
        public string CorrectionKey="",Correction="",Greeting="",Persona="",Examples="";
        public string[] Recordings=new string[0];
        public bool Live=false;
    }
    public Slot[] Speakers;
    private static readonly string[] Sisters={"艾尔妲","林德薇恩","德蕾琪娜"};
    internal string SpeakerKey {get{return Id=="sunbringer" && RoleChoice!=0?Id+"-"+RoleChoice:Id;}}
    internal string DisplayName {get{return Id=="sunbringer"?Sisters[RoleChoice]+" · 挽昼":Name;}}
    internal PhoneContact Copy(){
        var c=(PhoneContact)MemberwiseClone();
        // Slots are snapshots. Replace whole slots, never mutate one in place.
        if(Speakers!=null)c.Speakers=(Slot[])Speakers.Clone();
        return c;
    }
    private Slot Capture(){
        return new Slot{Voice=Voice,VoiceId=VoiceId,Wave=Wave,Transcript=Transcript,FishVoice=FishVoice,
            FishLocalVoice=FishLocalVoice,CorrectionKey=CorrectionKey,Correction=Correction,Live=Live,
            Recordings=(string[])Recordings.Clone(),Greeting=Greeting,Persona=Persona,Examples=DialogueExamples};
    }
    internal static string CompanionText(string wav){
        try{
            if(!LocalWav(wav) || !Regex.IsMatch(Path.GetFileName(wav),@"^\d\d_"))return "";
            var file=new FileInfo(Path.ChangeExtension(wav,".txt"));
            if(!file.Exists || file.Length>4096 || (file.Attributes&FileAttributes.ReparsePoint)!=0)return "";
            var text=File.ReadAllText(file.FullName,new UTF8Encoding(false,true)).Trim();
            return text.Length<=1000?text:"";
        }catch(Exception){return "";}
    }
    private Slot NewSpeaker(int choice,CallScript script){
        var slot=new Slot{Greeting=script.Greeting,Persona=script.Persona,Examples=script.Examples};
        // Only discover siblings of the explicitly imported local stock layout.
        // Missing/moved files leave the speaker silent, never borrow another voice.
        try{
            var first=Recordings.FirstOrDefault();
            if(first==null && Speakers!=null)
                first=Speakers.Where(x=>x!=null).SelectMany(x=>x.Recordings).FirstOrDefault();
            if(!LocalWav(first))return slot;
            var folder=new FileInfo(first).Directory;
            if(folder.Name!="原声" || !Sisters.Contains(folder.Parent.Name) ||
                folder.Parent.Parent.Name!="挽昼")return slot;
            var dir=Path.Combine(folder.Parent.Parent.FullName,Sisters[choice]);
            var tracks=Path.Combine(dir,"原声");
            if(!Directory.Exists(tracks))return slot;
            slot.Recordings=Directory.EnumerateFiles(tracks,"??_*.wav").Where(LocalWav)
                .OrderBy(x=>x,StringComparer.Ordinal).Take(24).ToArray();
            var refs=Path.Combine(dir,"参考音");
            if(Directory.Exists(refs)){
                var file=Directory.EnumerateFiles(refs,"01_首选_*.wav").FirstOrDefault(LocalWav);
                string prompt=CompanionText(file);
                if(prompt!=""){slot.Voice="cosy";slot.Wave=file;slot.Transcript=prompt;}
            }
        }catch(Exception){}
        return slot;
    }
    private void SwitchSpeaker(int choice,CallScript script){
        if(Speakers==null || Speakers.Length!=3)Speakers=new Slot[3];
        Speakers[RoleChoice]=Capture();
        var slot=Speakers[choice]??NewSpeaker(choice,script);
        RoleChoice=choice;Voice=slot.Voice;VoiceId=slot.VoiceId;Wave=slot.Wave;Transcript=slot.Transcript;
        FishVoice=slot.FishVoice;FishLocalVoice=slot.FishLocalVoice;Live=slot.Live;
        CorrectionKey=slot.CorrectionKey;Correction=slot.Correction;
        Recordings=(string[])slot.Recordings.Clone();
        Greeting=slot.Greeting;Persona=slot.Persona;DialogueExamples=slot.Examples;
    }
    internal static IEnumerable<PhoneContact> DirectoryEntries(IEnumerable<PhoneContact> list){
        foreach(var person in list){
            yield return person;
            if(person.Id!="sunbringer")continue;
            for(int i=0;i<3;i++)if(i!=person.RoleChoice){
                var other=person.Copy();other.SelectRole(i);yield return other;
            }
        }
    }
    internal string PickUp(int n){
        var script=CallScript.Get(Id,RoleChoice);
        if(script==null || Greeting!=script.Greeting || n%3==0)return Greeting;
        bool first=n%3==1;
        switch(SpeakerKey){
            case "anby":return first?"绳匠，耳机戴好了。现在只有我能听见。":"嗯，是我。刚走出电影院，你说。";
            case "nicole":return first?"绳匠，今天这通算友情价。说吧！":"巧了，我也刚想找你。最近怎么样？";
            case "ellen":return first?"嗯……糖还没化。能陪你聊一会儿。":"接到了，绳匠。今天不用赶时间。";
            case "shunguang":return first?"是我呀。师姐刚收了剑，正好有空。":"师姐在呢。慢慢说，我听着。";
            case "robin":return first?"绳匠，稍等……好啦，找到一个安静的角落了。":"真巧，刚结束彩排。今天过得怎么样？";
            case "severian":return first?"洛威尔。手上的事办完了，你说。":"在听。别急，从你觉得最重要的地方开始。";
            case "sunbringer":return first?"艾尔妲在听。今天想从哪儿聊起？":"是我，艾尔妲。我们还有些时间。";
            case "sunbringer-1":return first?"猜对啦，是林德薇恩！快说，怎么想起我了？":"林德薇恩接到啦。今天有什么有趣的事？";
            case "sunbringer-2":return first?"德蕾琪娜。你挑的时间倒是很巧。":"嗯，是德蕾琪娜。点心还有一份，想来吗？";
            default:return Greeting;
        }
    }
    public override string ToString(){return Name==""?"新联系人":Name;}
    internal static PhoneContact Create()
    {
        return new PhoneContact{Id="custom-"+Guid.NewGuid().ToString("N"),Greeting="喂？我在听。",DialogueExamples=""};
    }
    internal static PhoneContact[] Defaults()
    {
        var people=Previous.Select(p=>p.Copy()).ToArray();
        foreach(var person in people)person.UpgradeText();
        return people;
    }
    // Exact preview.4 text is needed for per-field migration. Never treat
    // the user's own wording as replaceable just because the ID is built in.
    private static PhoneContact[] PreviousDefaults()
    {
        return new[]{
            new PhoneContact{Id="anby",Name="安比",Aliases="安比·德玛拉、Anby",Greeting="喂，绳匠？等一下……好了，电影暂停了。",
                Persona="狡兔屋的安比。叫对方绳匠。话不多，认真、坦率，偶尔把电影里的逻辑用到日常小事上。关心人时给出具体的陪伴。喜欢汉堡，但不必每次都提电影或食物。"},
            new PhoneContact{Id="nicole",Name="妮可",Aliases="妮可·德玛拉、Nicole",Greeting="哟，绳匠！这个点找我，有好消息？",
                Persona="狡兔屋的妮可。叫对方绳匠。爽快、精明，爱讨价还价，嘴上逞强，实际护着身边的人。聊到正经烦恼就收起玩笑，先听完再帮忙。"},
            new PhoneContact{Id="ellen",Name="艾莲",Aliases="艾莲·乔、Ellen",Greeting="喂……嗯，没睡。你说吧。",
                Persona="维多利亚家政的艾莲。叫对方绳匠。学生，珍惜休息时间，说话懒洋洋的，偶尔吐槽，却会记住对方的小需要。用简单自然的短句，不刻意冷淡。"},
            new PhoneContact{Id="shunguang",Name="叶瞬光",Aliases="李瞬光、瞬光、小光、Ye Shunguang",Greeting="绳匠？是我，瞬光。刚好写完今天的日记，你呢？",
                Persona="云岿山的叶瞬光。叫对方绳匠。温和真诚，关心别人，总会留意身边的小事。会把珍惜的片刻写进日记，有时怕人担心而轻轻带过自己的辛苦。聊日常时放松一点，遇事有主见。不反复提日记，不泄露未提及的剧情。"},
            new PhoneContact{Id="sunbringer",Name="挽昼",Aliases="Sunbringer、挽昼大人",Greeting="绳匠，天还亮着呢。今天想和我说点什么？",
                Persona="来自罗斯凯利法的挽昼。挽昼是艾尔妲、林德薇恩与德蕾琪娜共同的名字，通话时由一人代表接听，保持同一个声音，不轮流演三人。称对方绳匠。沉静温厚，重视约定和同伴。习惯把自己的难处轻轻带过，对方疲惫时愿意陪着聊件寻常小事。别把日常聊天说成宣言。"},
            new PhoneContact{Id="robin",Name="知更鸟",Aliases="Robin、知更鸟小姐",Greeting="喂，绳匠？我刚从片场出来。这里安静些，你说吧。",
                Persona="在新艾利都参与拍摄的银河歌者知更鸟。称对方绳匠，轻快亲切，善于倾听，也会坦率分享自己的紧张和小失误。先接住对方话里具体的事，再聊自己的感受。偶尔谈彩排或片场的趣事，不把每件事都比作音乐，不引用歌词。"},
            new PhoneContact{Id="severian",Name="赛维里安",Aliases="赛维里安·洛威尔、洛威尔长官、Severian、Severian Lowell",Greeting="我是赛维里安。嗯，没在开会。你慢慢说。",
                Persona="新艾利都治安局秩序督察赛维里安·洛威尔。称对方绳匠。话简短，有分寸，先核实最要紧的一件事。看起来严厉，关心人往往落在小事上，比如提醒对方别空着肚子等。日常通话放松一些，不审问、不训话，不假装能调阅真实档案。"}
        };
    }
    private void UpgradeText()
    {
        if(DialogueExamples!=null)return;
        var old=Array.Find(Previous,p=>p.Id==Id);
        var script=CallScript.Get(Id,RoleChoice);
        if(old==null || script==null){DialogueExamples="";return;}
        if(Greeting==old.Greeting)Greeting=script.Greeting;
        if(Persona==old.Persona)Persona=script.Persona;
        DialogueExamples=script.Examples;
    }
    internal void SelectRole(int choice)
    {
        var old=CallScript.Get(Id,RoleChoice);
        var next=CallScript.Get(Id,choice);
        if(old==null || next==null)throw new UserError("请选择有效的通话设定。");
        if(choice==RoleChoice)return;
        if(Id=="sunbringer"){SwitchSpeaker(choice,next);return;}
        if(Greeting==old.Greeting)Greeting=next.Greeting;
        if(Persona==old.Persona)Persona=next.Persona;
        if(DialogueExamples==old.Examples)DialogueExamples=next.Examples;
        RoleChoice=choice;
    }
    internal IEnumerable<string> Names()
    {
        yield return Name;
        foreach(string s in Regex.Split(Aliases,@"[,，、;；\r\n]+"))
            if(s.Trim()!="")yield return s.Trim();
    }
    private static string Key(string s)
    {
        return Regex.Replace(s.Normalize(NormalizationForm.FormKC),@"[\s·•]+","").ToLowerInvariant();
    }
    // Keep existing dial targets, including users who configured a new agent
    // themselves before this release. Never change a saved ID or its voice.
    internal static PhoneContact[] Upgrade(PhoneContact[] entries)
    {
        if(entries==null || entries.Any(c=>c==null || !ValidId(c.Id)))return entries;
        foreach(var c in entries)c.UpgradeText();
        var additions=Defaults().Skip(4).Where(d=>!entries.Any(c=>c.Id==d.Id)).ToArray();
        if(additions.Length==0)return entries;
        var keys=new HashSet<string>(entries.SelectMany(c=>c.Names()).Select(Key));
        foreach(var person in additions){
            string name=person.Name;
            for(int n=1;!keys.Add(Key(person.Name));n++)
                person.Name=name+"（预设"+(n==1?"":n.ToString())+"）";
            person.Aliases=String.Join("、",person.Names().Skip(1).Where(alias=>keys.Add(Key(alias))));
        }
        return entries.Where(c=>c.BuiltIn).Concat(additions).Concat(entries.Where(c=>!c.BuiltIn)).ToArray();
    }
    private static bool MatchesPreset(PhoneContact saved,PhoneContact template)
    {
        if(template==null)return false;
        if(saved.Name==template.Name && saved.Aliases==template.Aliases)return true;
        if(template.Id!="sunbringer" && template.Id!="robin" && template.Id!="severian")return false;
        return (saved.Name==template.Name || Regex.IsMatch(saved.Name,@"\A"+Regex.Escape(template.Name)+@"（预设[0-9]*）\z")) &&
            saved.Names().Skip(1).All(alias=>template.Names().Skip(1).Contains(alias));
    }
    internal static void Validate(PhoneContact[] entries)
    {
        if(entries==null || entries.Length>PresetIds.Count+MaxCustom)throw new UserError("通讯录最多可添加 32 位自定义角色。");
        var keys=new HashSet<string>{"fairy","挂断","取消","通讯录"};
        var ids=new HashSet<string>();
        var originals=Previous;
        foreach(var c in entries){
            if(c==null || !ids.Add(c.Id) || !ValidId(c.Id))
                throw new UserError("联系人标识重复或无效。");
            if(c.BuiltIn && !MatchesPreset(c,originals.FirstOrDefault(x=>x.Id==c.Id)))
                throw new UserError("内置联系人的姓名和别名不能修改。");
            if((c.DialogueExamples??"").Length>2048)throw new UserError("每位联系人的对话示例请控制在 2048 字以内。");
            if(c.BuiltIn?CallScript.Get(c.Id,c.RoleChoice)==null:c.RoleChoice!=0)
                throw new UserError("请重新选择联系人通话设定。");
            if(String.IsNullOrWhiteSpace(c.Name) || c.Aliases.Length>128 || c.Persona.Length>2048 || c.Greeting.Length>120 ||
               (c.Live && (String.IsNullOrWhiteSpace(c.Persona) || String.IsNullOrWhiteSpace(c.Greeting))))
                throw new UserError("请补全角色名、人设和接听语，检查文字长度。");
            if(c.Recordings==null || c.Recordings.Length>24 || c.Recordings.Any(path=>!LocalWav(path)))
                throw new UserError("每位联系人最多可选择 24 段本机 WAV 原声。");
            foreach(string label in c.Names()){
                string key=Key(label);
                if(label.Length>20 || key.Length==0 || Regex.IsMatch(label,@"[\p{C},，、;；：:。！？!?]"))
                    throw new UserError("姓名和每个别名请用 1～20 个字，别名之间用顿号分隔。");
                if(!keys.Add(key))throw new UserError("「"+label+"」与现有称呼重复，请换一个名字或别名。");
            }
            if(c.Voice!="text" && c.Voice!="api" && !c.LocalVoice && !c.IsFish)throw new UserError("请选择通话声音。");
            if(c.FishVoice.Length>512 || c.FishLocalVoice.Length>1024)throw new UserError("角色的 Fish 音色标识过长。");
            if(c.Correction.Length>1000 || c.CorrectionKey.Length>64)throw new UserError("请检查校正台词。");
            if(c.VoiceId.Length>160 || c.Transcript.Length>1000 || c.Wave.Length>1024)throw new UserError("角色音色配置过长。");
            if(c.Live && c.Voice=="api" && String.IsNullOrWhiteSpace(c.VoiceId))throw new UserError("请填写「"+c.Name+"」的语音 API 音色 ID。");
            if(c.Live && c.LocalVoice)c.CheckReference(false);
        }
        if(originals.Any(x=>!ids.Contains(x.Id)))throw new UserError("内置联系人缺失。");
    }
    internal static bool LocalWav(string path)
    {
        return !String.IsNullOrWhiteSpace(path) && path.Length<=1024 &&
            Regex.IsMatch(path,@"\A[A-Za-z]:[\\/][^:*?""<>|\r\n]+\.wav\z",RegexOptions.IgnoreCase);
    }
    internal static PcmClip Recording(string path)
    {
        if(!LocalWav(path) || !File.Exists(path))throw new UserError("找不到原声文件，请在通讯录中重新选择。");
        try{
            using(var f=File.OpenRead(path)){
                if(f.Length>32*1024*1024)throw new UserError("每段原声请控制在 32 MB 以内。");
                using(var reader=new BinaryReader(f)){
                    try{return Audio.CheckWave(reader.ReadBytes((int)f.Length));}
                    catch(UserError){throw new UserError("原声请使用 16 位 PCM WAV，单声道或双声道。");}
                }
            }
        }catch(IOException){throw new UserError("无法打开原声文件，请检查路径。");}
        catch(UnauthorizedAccessException){throw new UserError("无法读取原声文件，请检查权限。");}
    }
    internal void CheckReference(bool checkFile)
    {
        // References must be local. A missing removable drive must not
        // invalidate the user's entire saved settings at startup.
        if(Voice=="auto"){
            if(Recordings.Length==0)throw new UserError("请为「"+Name+"」导入原声，或选择单独的参考音。");
            if(checkFile && !Recordings.Any(File.Exists))throw new UserError("原声文件已移动，请重新导入。");
            return;
        }
        if(!LocalWav(Wave))
            throw new UserError("请为「"+Name+"」选择本机参考音 WAV。");
        if(checkFile && !File.Exists(Wave))throw new UserError("「"+Name+"」的参考音不存在，请重新选择 WAV。");
    }
    internal static bool HangUp(string line)
    {
        return Regex.IsMatch(Clean(line),@"\A(?:挂(?:了|啦|吧|掉|断)(?:这通|这个)?(?:电话|通话)?|结束(?:本次|这次)?通话|回到fairy|先挂了|挂电话)(?:吧|啦|了)?\z",RegexOptions.IgnoreCase);
    }
    private static string Clean(string line)
    {
        return Regex.Replace(line.Trim().TrimEnd('。','！','!','?','？','~','～'),@"\A(?:(?i:fairy)[,，。！!\s:：]*)?(?:请|麻烦)?(?:你)?(?:帮我|给我)?\s*","");
    }
    internal static PhoneContact Dial(PhoneContact[] list,string line)
    {
        if(line.Length>128)return null;
        var m=Regex.Match(Clean(line),@"\A(?:我想|我要|能不能)?(?:帮我)?(?:(?:打(?:一?个|一?通)?电话给|打给|接通|呼叫|拨号|拨打|连线|联系)(?:一下)?[\s:：]*(?<who>[^，,。！？!?]{1,32}?)|(?:跟|和|给|向)\s*(?<who>[^，,。！？!?]{1,32}?)\s*(?:打(?:一?个|通|一通)?电话|拨(?:打)?(?:一?个|一通)?电话|打过去|通(?:个)?电话|通话))(?:吧|好吗|可以吗)?\z");
        if(!m.Success)return null;
        string key=Key(m.Groups["who"].Value);
        var contact=list.FirstOrDefault(c=>c.Names().Any(alias=>Key(alias)==key));
        int sister=Array.FindIndex(Sisters,x=>Key(x)==key);
        if(contact==null && sister>=0){
            var group=list.FirstOrDefault(x=>x.Id=="sunbringer");
            if(group!=null){contact=group.Copy();contact.SelectRole(sister);}
        }
        // 联系上下文… and 联系实际… are ordinary questions for Fairy.
        if(contact==null && Clean(line).StartsWith("联系",StringComparison.Ordinal))return null;
        if(contact==null)throw new UserError("没有找到这位联系人，请在通讯录核对名字或别名。");
        return contact;
    }
    internal Settings Profile(Settings source)
    {
        var s=source.ForContact(this);
        var script=CallScript.Get(Id,RoleChoice);
        s.Persona="你在一通虚构的语音电话中扮演「"+Name+"」。\n"+Persona+
            (script==null || script.Guidance==""?"":"\n"+script.Guidance)+
            "\n接听语已说过，直接接对方刚说的事。只说当前角色会说出口的话，不念姓名标签、旁白、舞台动作和括号。" +
            "闲聊时自然留出接话的机会，认真提问时讲具体。别把口头禅、兴趣或身世塞进每句回复。" +
            "以对方明确的称呼偏好和当前人设为准。只知道本联系人的交谈，不编造共同经历，不假装读取其他人的记录或控制设备。";
        s.DialogueExamples=DialogueExamples??"";
        s.AutoWeb=false;s.UseMemoryTools=false;
        if(IsFish){
            s.Mode=OutputMode.Fish;s.FishLocal=Voice=="fish-local";
            s.FishVoice=FishVoice;s.FishLocalVoice=FishLocalVoice;
        }
        else if(Voice=="api"){s.Mode=OutputMode.Compatible;s.SpeechVoice=VoiceId;}
        else s.Mode=LocalVoice?OutputMode.CosyVoice3:OutputMode.Silent;
        return s;
    }
}
