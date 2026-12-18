using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Collections.Generic;

internal static class PhoneChecks
{
    private static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception("FAIL "+name);
        Console.WriteLine("PASS "+name);
    }
    public static void Main(string[] args)
    {
        try { Run(args); }
        catch(Exception e){Console.Error.WriteLine(e.GetType().Name+" "+e.Message);Environment.ExitCode=1;}
    }
    private static void Run(string[] args)
    {
        // No access to production settings, provider accounts or the microphone.
        string temp=args[0];
        DailyChecks.Run(temp);
        var store=new SettingsStore(temp);
        var pcm=new byte[8000];
        for(int i=500;i<1250;i++){pcm[i*2]=0;pcm[i*2+1]=192;}
        var src=new PcmClip(pcm,0,pcm.Length,8000,1);
        var quietClip=Playback.WithGain(src,50);
        Check(BitConverter.ToInt16(quietClip.Data,1200)==-8192 &&
              BitConverter.ToInt16(src.Data,1200)==-16384,"per-clip volume scaling leaves original PCM intact");
        Check(Playback.Peaks(src,1090).Max()>65 && Playback.Peaks(src,3500).Max()==0 &&
              Playback.Peaks(Playback.WithGain(src,0),1000).Max()==0,"meter follows output samples and returns to silence");
        var original=new Settings{ChatUrl="http://127.0.0.1:1",ChatKey="test",Model="test",
            SpeechUrl="http://127.0.0.1:1",SpeechModel="fixture",SpeechVoice="base"};
        var serializer=new JavaScriptSerializer();
        var migrated=serializer.Deserialize<Settings>("{\"Model\":\"old\"}");
        Check(migrated.Contacts.Length==7&&migrated.Contacts.All(c=>!c.Live),"seven default contacts with live calls disabled");
        var people=original.Contacts;
        PhoneContact.Validate(people);
        var scripts=people.Select(p=>p.Profile(original).Examples).ToArray();
        Check(scripts.Distinct().Count()==people.Length && scripts.All(t=>t.Split(new[]{"你　"},StringSplitOptions.None).Length>=5),
            "all seven agents have distinct example sets with at least four exchanges each");
        for(int i=0;i<people.Length;i++){
            var role=people[i].Profile(original);
            var body=Provider.ChatBody(role,new Turn[0],"在听吗？",null,"");
            var msgs=(List<object>)body["messages"];
            var sent=serializer.Deserialize<Dictionary<string,object>>(serializer.Serialize(msgs[0]));
            var prompt=(string)sent["content"];
            Check(msgs.Count==2 && prompt.Contains(scripts[i]) && !prompt.Contains(original.Examples) &&
                scripts.Where((_,j)=>i!=j).All(t=>!prompt.Contains(t)) && !body.ContainsKey("tools"),
                "only current agent examples in system message "+people[i].Id);
        }
        Check(people[3].Greeting.Contains("师姐") && !people[3].Greeting.Contains("绳匠") &&
            !people[3].Greeting.Contains("师弟") && !people[3].Greeting.Contains("师妹") &&
            people[3].Persona.Contains("二师姐"),"neutral greeting for Ye Shunguang");
        var legacy=serializer.Serialize(people.Select(c=>new {c.Id,c.Name,c.Aliases,c.Greeting,c.Persona}).ToArray());
        var saved=serializer.Deserialize<PhoneContact[]>(legacy);
        saved[3].Greeting="绳匠？是我，瞬光。刚好写完今天的日记，你呢？";
        saved[3].Persona="云岿山的叶瞬光。叫对方绳匠。温和真诚，关心别人，总会留意身边的小事。会把珍惜的片刻写进日记，有时怕人担心而轻轻带过自己的辛苦。聊日常时放松一点，遇事有主见。不反复提日记，不泄露未提及的剧情。";
        saved[0].Greeting="保留这句";saved[0].Persona="保留自定义人设";
        saved[0].FishLocalVoice="voice-A";saved[0].Live=true;
        SettingsStore.WriteProtected(Path.Combine(temp,"services.dat"),new {Contacts=saved});
        var refreshed=store.Load();
        refreshed.ChatUrl=original.ChatUrl;refreshed.Model=original.Model;refreshed.ChatKey=original.ChatKey;
        var current=refreshed.Contacts;
        Check(current[3].Greeting==people[3].Greeting && current[3].Persona==people[3].Persona &&
            current[0].Greeting=="保留这句" && current[0].Persona=="保留自定义人设" &&
            current[0].Live && current[0].FishLocalVoice=="voice-A" &&
            current.Select(p=>p.Profile(refreshed).Examples).SequenceEqual(scripts),"legacy settings update only untouched text");
        var ye=current[3];
        var sun=current[4];
        string ownerKey=MemoryBook.Profile(refreshed),sunKey=MemoryBook.Profile(sun.Profile(refreshed));
        ye.SelectRole(1);
        Check(ye.Greeting.Contains("小师弟") && ye.Profile(refreshed).Persona.Contains("对方是哲"),"fixed choice for Wise");
        ye.Greeting="我的接听语";ye.DialogueExamples="";ye.SelectRole(2);
        sun.Voice="fish-local";sun.FishLocalVoice="sun-local";
        sun.SelectRole(1);
        Check(sun.Greeting.Contains("林德薇恩") && sun.DialogueExamples.Contains("林德薇恩") &&
            sun.Profile(refreshed).Persona.Contains("这通电话仅由林德薇恩接听"),"Sunbringer second speaker");
        sun.SelectRole(2);
        store.Save(refreshed);refreshed=store.Load();
        ye=refreshed.Contacts[3];sun=refreshed.Contacts[4];
        Check(ye.Profile(refreshed).Persona.Contains("对方是铃") && ye.Greeting=="我的接听语" &&
            ye.Profile(refreshed).Examples=="" && !serializer.Serialize(Provider.ChatBody(
                ye.Profile(original),new Turn[0],"你好",null,"")).Contains("对话示例"),"honor custom greeting and cleared examples after restart");
        Check(sun.RoleChoice==2 && sun.Greeting.Contains("德蕾琪娜") && sun.DialogueExamples.Contains("德蕾琪娜") &&
            !sun.DialogueExamples.Contains("林德薇恩") && sun.FishLocalVoice=="" && !sun.Live &&
            MemoryBook.Profile(sun.Profile(refreshed))!=sunKey && MemoryBook.Profile(refreshed)==ownerKey,
            "third speaker isolated after restart");
        var other=sun.Copy();other.SelectRole(1);
        Check(MemoryBook.Profile(other.Profile(refreshed))!=sunKey &&
            MemoryBook.Profile(other.Profile(refreshed))!=MemoryBook.Profile(sun.Profile(refreshed)),"three distinct books");
        Check(PhoneContact.Dial(refreshed.Contacts,"呼叫林德薇恩").SpeakerKey=="sunbringer-1","specific sister by name");
        Check(ye.PickUp(1)=="我的接听语" && other.PickUp(1)!=other.PickUp(2),"custom greeting wins over rotation");
        ye.SelectRole(0);
        Check(ye.Greeting=="我的接听语" && ye.DialogueExamples=="" &&
            ye.Profile(refreshed).Persona.Contains("身份未明确"),"return to neutral preserves manual edits");
        sun.Persona="自定义口吻";sun.DialogueExamples="我的示例";sun.SelectRole(0);
        Check(sun.Greeting.Contains("艾尔妲") && sun.Persona!="自定义口吻" && sun.FishLocalVoice=="sun-local","first speaker retains settings");
        sun.SelectRole(2);Check(sun.Persona=="自定义口吻" && sun.DialogueExamples=="我的示例","manual profile and examples retained per speaker");
        sun.DialogueExamples=new string('例',2049);
        bool tooLong=false;try{PhoneContact.Validate(refreshed.Contacts);}catch(UserError){tooLong=true;}
        Check(tooLong,"reject excessive examples");
        store.Forget();
        foreach(var test in new[]{new[]{"挽昼","Sunbringer"},new[]{"知更鸟","Robin"},new[]{"赛维里安","Severian Lowell"}}){
            var who=PhoneContact.Dial(people,"打给"+test[0]);
            Check(who.Name==test[0] && who.BuiltIn && !who.Live && who.Recordings.Length==0 && who.Greeting!="" &&
                who.Persona!="" && who==PhoneContact.Dial(people,"呼叫"+test[1]),"dial new contact "+test[0]);
            var active=who.Copy();
            active.Recordings=new[]{Path.Combine(temp,"quiet.wav")};active.Voice="auto";active.Live=true;
            var prepared=new CallerVoice.Prepared{Text="就绪",Key=CallerVoice.Key(active),Rate=16000,Frames=16000};
            CallerVoice.SavePreview(active.Profile(store.Load()),prepared);
            Check(CallerVoice.Read(store,active)!=null,"new caller uses local protected voice cache "+test[0]);
        }
        CallerVoice.ClearAll(store);
        var old=people.Take(4).Select(p=>p.Copy()).ToList();
        old[0].Greeting="自定义的开场";old[0].Voice="api";old[0].VoiceId="kept";old[0].Live=true;
        for(int i=0;i<32;i++){
            var c=PhoneContact.Create();c.Name=i==0?"知更鸟":"旧联系人"+i;
            if(i==1)c.Aliases="Robin、Severian Lowell";
            old.Add(c);
        }
        SettingsStore.WriteProtected(Path.Combine(temp,"services.dat"),new {Contacts=old.ToArray()});
        var upgraded=store.Load();
        store.Save(upgraded);upgraded=store.Load();
        Check(upgraded.Contacts.Length==39 && upgraded.Contacts.Count(c=>c.BuiltIn)==7 &&
            upgraded.Contacts[0].Greeting=="自定义的开场" && upgraded.Contacts[0].VoiceId=="kept" && upgraded.Contacts[0].Live &&
            PhoneContact.Dial(upgraded.Contacts,"拨打知更鸟").Id==old[4].Id &&
            PhoneContact.Dial(upgraded.Contacts,"拨打Robin").Id==old[5].Id &&
            upgraded.Contacts.Where(c=>c.BuiltIn).All(c=>PhoneContact.Dial(upgraded.Contacts,"打给"+c.Name)==c),
            "preview 2 upgrade preserves 32 custom people, duplicate names and aliases, old voices and call opt-ins");
        store.Forget();
        foreach(var name in new[]{"叶瞬光","李瞬光","小光","瞬光","Ye Shunguang"})
            Check(PhoneContact.Dial(people,"Fairy，帮我打电话给"+name+"。").Id=="shunguang","alias "+name);
        Check(PhoneContact.Dial(people,"我想和李瞬光通个电话。").Id=="shunguang","natural request");
        Check(PhoneContact.Dial(people,"不要给安比打电话")==null &&
              PhoneContact.Dial(people,"我昨天给艾莲打电话了")==null &&
              PhoneContact.Dial(people,"记住给妮可打电话")==null &&
              PhoneContact.Dial(people,"联系上下文解释一下")==null,"no accidental dial");
        Check(PhoneContact.HangUp("挂断吧") && PhoneContact.HangUp("结束通话") &&
              !PhoneContact.HangUp("别挂断电话"),"hang-up intent");
        var extra=PhoneContact.Create();extra.Name="小满";extra.Persona="开花店";
        extra.Live=true;extra.Voice="api";extra.VoiceId="id-51";extra.Aliases="满满";
        original.Contacts=people.Concat(new[]{extra}).ToArray();
        store.Save(original);
        original=store.Load();
        var call=PhoneContact.Dial(original.Contacts,"给满满打个电话").Profile(original);
        Check(call.SpeechVoice=="id-51"&&original.SpeechVoice=="base"&&call.Mode==OutputMode.Compatible,
            "contact selects voice without changing the owner's setting");
        var book=new MemoryBook(store,call);
        book.RememberRound("问候","收到");book.Command("记住我的雨伞是蓝色的");
        original.Contacts.Last().Name="秋天";store.Save(original);original=store.Load();
        var renamed=original.Contacts.Last().Profile(original);
        var kept=new MemoryBook(store,renamed);
        Check(kept.Count==1 && kept.Notes.Contains("蓝色"),"stable identity and encrypted restart after rename");
        Check(new MemoryBook(store,original).Count==0 && new MemoryBook(store,original).Notes=="" &&
            original.Contacts.Take(4).All(c=>new MemoryBook(store,c.Profile(original)).Notes==""),
            "no cross-contact recall or Fairy changes");
        var json=serializer.Serialize(Provider.ChatBody(renamed,kept.HistoryFor("你好"),"你好",null,kept.Notes));
        Check(json.Contains("开花店") && !json.Contains("id-51") && !json.Contains("Fairy") &&
            !json.Contains("tools") && !json.Contains("叶瞬光"),"no directory, voice or unrelated tools in the prompt");
        var synthetic=people[1].Copy();
        synthetic.Recordings=new[]{Path.Combine(temp,"quiet.wav")};
        File.WriteAllBytes(synthetic.Recordings[0],Microphone.Pack(new byte[96000]));
        Check(!synthetic.Live && !synthetic.NeedsAnalysis,"playback-only recordings never opt into synthesis");
        synthetic.Voice="auto";synthetic.Live=true;
        var unsaved=synthetic.Profile(original);
        unsaved.Owner=null;
        var staged=new CallerVoice.Prepared{Text="合成测试",Key=CallerVoice.Key(synthetic),Rate=16000,Frames=48000};
        var data=File.ReadAllBytes(synthetic.Recordings[0]);
        CallerVoice.StoreGreeting(unsaved,staged,data,CancellationToken.None);
        Check(!File.Exists(Path.Combine(temp,"caller-nicole.dat")),"unsaved preview has no persistent voice or transcript");
        var approved=synthetic.Profile(original);
        CallerVoice.SavePreview(approved,staged);
        var stored=CallerVoice.Read(store,synthetic);
        Check(stored!=null && data.SequenceEqual(CallerVoice.CachedGreeting(approved,stored)),"save reuses prepared greeting");
        var protectedVoice=File.ReadAllBytes(Path.Combine(temp,"caller-nicole.dat"));
        Check(!System.Text.Encoding.UTF8.GetString(protectedVoice).Contains("合成测试"),"no cleartext transcript on disk");
        synthetic.Correction="手动更正";synthetic.CorrectionKey=staged.Key;
        Check(CallerVoice.CachedGreeting(approved,stored)==null && stored.Prompt(synthetic)=="手动更正","correction bound to selected recording");
        synthetic.Recordings=new[]{Path.Combine(temp,"different.wav")};
        Check(CallerVoice.Read(store,synthetic)==null,"replaced recording invalidates voice and correction");
        CallerVoice.ClearAll(store);
        if(args.Length!=2)return;
        // Two synthetic Windows reference samples. Do not use the default recording.
        original.CosyVoiceRoot=args[1];
        var voices=Audio.Voices().ToArray();Check(voices.Length>0,"Windows test voices");
        const string zh="你好，这是一段来自本机的语音试听。今天我很高兴收到你的来电。";
        const string en="Hello. This is a short voice test. Thank you for calling me today.";
        var cancel=CancellationToken.None;
        var quiet=Path.Combine(temp,"quiet.wav");
        File.WriteAllBytes(quiet,Microphone.Pack(new byte[96000]));
        const string welcome="你好，你现在能听到我说话吗？";
        byte[] first=null;
        try{
            for(int step=0;step<3;step++){
                int i=step%2;
                var contact=original.Contacts[i].Copy();
                var file=Path.Combine(temp,"test-speaker"+i+".wav");
                contact.Live=true;contact.Voice=i==0?"auto":"cosy";
                contact.Greeting=welcome;
                if(i==0)contact.Recordings=new[]{quiet,file};else contact.Wave=file;
                bool english=i==1 && voices.Length>1;
                if(step<2)File.WriteAllBytes(file,
                    Audio.Synthesize(english?voices.Last():voices[0],english?en:zh,cancel));
                var profile=contact.Profile(original);
                var time=System.Diagnostics.Stopwatch.StartNew();
                var plan=CallerVoice.Prepare(profile,cancel).GetAwaiter().GetResult();
                Check(plan.Text.Length>5 && plan.Rate>0 && plan.Frames>0 && plan.Index==(i==0?1:0),
                    "offline selection + transcript "+i+" "+time.ElapsedMilliseconds+" ms");
                time.Restart();
                var clip=CosyVoice.Speak(profile,welcome,cancel,true).GetAwaiter().GetResult();
                if(step==0)first=clip;
                if(step==2)Check(first.SequenceEqual(clip),"same greeting from protected cache "+time.ElapsedMilliseconds+" ms");
                Audio.CheckWave(clip);
                Check(clip.Length>12000 && clip.Skip(200).Any(b=>b>10),"CosyVoice3 caller "+i+" WAV bytes "+clip.Length);
                File.WriteAllBytes(Path.Combine(temp,"out-"+step+".wav"),clip);
                if(step==2){
                    contact.Greeting="接听语已改变。";
                    Check(CallerVoice.CachedGreeting(profile,plan)==null,"new greeting invalidates old clip");
                    contact.Greeting=welcome;contact.CorrectionKey=plan.Key;contact.Correction=zh;
                    Check(CallerVoice.CachedGreeting(profile,plan)==null,"corrected transcript invalidates old clip");
                    var response=CosyVoice.Speak(profile,"好的，我在听。",cancel).GetAwaiter().GetResult();
                    Check(response.Length>12000 && !first.SequenceEqual(response),"fresh reply after switching back");
                    File.SetLastWriteTimeUtc(file,File.GetLastWriteTimeUtc(file).AddSeconds(3));
                    Check(CallerVoice.Read(store,contact)==null,"changed file invalidates selected segment");
                }
            }
            CallerVoice.ClearAll(store);
            Check(Directory.GetFiles(temp,"caller-*.dat").Length==0,"cleared caller cache");
        }finally{CosyVoice.Stop();}
    }
}
