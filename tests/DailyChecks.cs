using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

internal static class DailyChecks {
    private static void Test(bool ok,string title){if(!ok)throw new Exception("FAIL "+title);Console.WriteLine("PASS "+title);}
    public static void Run(string temp){
        var store=new SettingsStore(temp);
        var s=new Settings{ChatUrl="http://127.0.0.1:7130",ChatKey="test",Model="test-daily",Owner=store};
        var person=PhoneContact.Defaults().First(x=>x.Id=="shunguang");
        var profile=s.ForContact(person);
        var b=new MemoryBook(store,profile);
        Test(!MemoryBook.Suggest && !VoiceDesk.Economy,"private opt-in defaults");
        b.Connect();b.RememberRound("我喜欢海边。","下次一起去吧。");
        Test(b.Timeline.Candidates.Count==0&&b.NoteCount==0,"no implicit long-term memory");
        MemoryBook.Suggest=true;
        b.RememberRound("我喜欢蓝色的伞。","记下这个颜色了。");
        b.RememberRound("明天有面试","祝你顺利。");
        b=new MemoryBook(store,profile);
        Test(b.Timeline.Candidates.Single()=="我喜欢蓝色的伞。" && b.Timeline.Follow=="面试"&&b.Timeline.Visits==1 && b.Timeline.First<=b.Timeline.Last,"separate candidates and interview continuity survive restart");
        Test(!new MemoryBook(store,s).Context(false).Contains("蓝色")&&new MemoryBook(store,s).Count==0,"contact context cannot appear in Fairy");
        b.Edit(null,new MemoryBook.Tag{Text="我喜欢蓝色的伞。",Pin=true,Kind="偏好"},b.Timeline.Candidates[0]);
        bool added;b.StoreNote("我喜欢 蓝色的伞",out added);
        Test(!added&&b.NoteCount==1&&b.Timeline.Candidates.Count==0&&b.Entries()[0].Pin,"promote, pin, normalized dedup");
        b.Edit(null,new MemoryBook.Tag{Text="暂时的事实",Until=DateTime.UtcNow.AddMilliseconds(230).Ticks});
        Thread.Sleep(280);
        Test(b.NoteCount==1&&!b.Context(true).Contains("暂时的事实"),"expiry applies without relaunch");
        b.Leave("下午来一趟");
        Test(b.Context(true).Contains("下午来一趟"),"recipient-only message in context");
        string backup=Path.Combine(temp,"test.fairy");
        try{
            b.Backup(backup);
            Test(!Encoding.UTF8.GetString(File.ReadAllBytes(backup)).Contains("蓝色"),"encrypted backup");
            b.ClearRecent();b.Edit(b.Notes,null);Test(b.Count==0&&b.Notes==""&&b.Timeline.Follow=="","clear short and delete long independently");
            bool denied=false;try{new MemoryBook(store,s).Restore(backup);}catch(UserError){denied=true;}
            Test(denied,"cross-role restore refused");
            b.Restore(backup);Test(b.Count==3&&b.Entries()[0].Pin,"encrypted restore with metadata");
            var d=SettingsStore.ReadProtected<MemoryBook.Data>(backup);
            d.Life.FollowDate=DateTime.Today.Ticks;
            SettingsStore.WriteProtected(backup,d);
            b.Restore(backup);Test(b.Opening("喂？").Contains("面试"),"next day callback");
            b.RememberRound("顺利。","太好了。");Test(!b.Opening("喂？").Contains("面试")&&!b.Context(true).Contains("下午来一趟"),"one-shot follow-up does not repeat");
        }finally{File.Delete(backup);MemoryBook.Suggest=false;}
        var tool=new MemoryTools(b,"我想专心工作");string act=null;
        tool.SuggestAction=x=>act=x;
        var body=Provider.ChatBody(s,b.History(),"我想专心工作",null,"",tool);
        Test(new JavaScriptSerializer().Serialize(body).Contains("suggest_desk_action"),"desk tool is offered by model protocol");
        tool.Accept("id","suggest_desk_action","{\"action\":\"focus\"}");
        Test(act==null&&tool.Execute(CancellationToken.None).Result.Contains("确认")&&act=="focus","model can propose but not execute");
        bool refused=false;
        try{new MemoryTools(b,"你好").Accept("id","suggest_desk_action","{\"action\":\"delete\"}");}catch(UserError){refused=true;}
        Test(refused,"unrequested and destructive tool actions refused");
        var pcm=new byte[16000];
        var clip=new PcmClip(pcm,0,pcm.Length,16000,1);
        Test(VoiceDesk.Shape(clip,"joy",1,CancellationToken.None).Rate>clip.Rate &&
             VoiceDesk.Shape(clip,"sleepy",1,CancellationToken.None).Rate<clip.Rate,"mood changes actual PCM timing");
        int frame=0,pause=0;
        var started=new ManualResetEventSlim();
        var output=Task.Run(()=>Playback.PlayControlled(clip,CancellationToken.None,n=>{
            Interlocked.Exchange(ref frame,n);if(n>700)started.Set();},()=>Volatile.Read(ref pause)==1));
        Test(started.Wait(3000),"silent Windows playback started");
        try{
            Interlocked.Exchange(ref pause,1);Thread.Sleep(85);int n=Volatile.Read(ref frame);
            Thread.Sleep(130);Test(n==Volatile.Read(ref frame)&&n<clip.Frames&&!output.IsCompleted,"interruption freezes playback cursor");
        }finally{Interlocked.Exchange(ref pause,0);}
        Test(output.Wait(3000)&&frame==clip.Frames,"cancelled interruption continues to final sample");
        string cache=Path.Combine(temp,"phrase-0.dat");
        try{
            var key=typeof(VoiceDesk).GetMethod("Key",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            string phrase=VoiceDesk.Lines[0];
            var wave=Microphone.Pack(new byte[16000]);
            SettingsStore.WriteProtected(cache,new VoiceDesk.Saved{Hash=(string)key.Invoke(null,new object[]{s,phrase}),Audio=Convert.ToBase64String(wave)});
            Test(VoiceDesk.Cached(s,phrase)&&VoiceDesk.Synthesize(s,phrase,false,CancellationToken.None).Result.Frames>0,"fixed phrase cache without network");
            s.VoiceName="another voice";Test(!VoiceDesk.Cached(s,phrase),"voice change invalidates phrase");
        }finally{File.Delete(cache);}
    }
}
