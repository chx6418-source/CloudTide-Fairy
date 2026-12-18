using System;
using System.Linq;
using System.Text;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

internal sealed partial class MemoryBook
{
    internal sealed class Round {
        public string question {get;set;}
        public string answer {get;set;}
        // Non-public, transient provider protocol data. Never serialized to a
        // notebook and never copied into the editable notes or wallpaper.
        internal string continuation;
    }
    internal sealed class Data {
        public List<Round> Recent=new List<Round>();
        public List<string> Notes=new List<string>();
        // Zero is also the value in notebooks created before 0.4.9.
        public int ContextRounds;
        public Details Life=new Details();
        public string Owner="";
    }
    private readonly string file;
    internal readonly int Limit;
    private Data state;
    internal bool Failed {get;private set;}
    internal string Notes {get{Prune();return String.Join(Environment.NewLine,state.Notes);}}
    internal int Count {get{return state.Recent.Count;}}
    internal int NoteCount {get{Prune();return state.Notes.Count;}}
    internal static string Profile(Settings s)
    {
        if(String.IsNullOrEmpty(s.Model))return "";
        string key=Settings.Endpoint(s.ChatUrl,Settings.ChatPath).AbsoluteUri+"\n"+s.Model+"\n"+s.ChatKey;
        if(s.Contact!=null)key+="\ncontact/"+s.Contact.SpeakerKey;
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","");
    }
    internal MemoryBook(SettingsStore store,Settings profile)
    {
        Settings.ValidateRecent(profile.RecentLimit);
        Limit=profile.RecentLimit;
        string id=Profile(profile);
        if(id==""){state=new Data();return;}
        file=Path.Combine(store.Folder,"memory-"+id+".dat");
        try{
            state=SettingsStore.ReadProtected<Data>(file);
            if(state.Recent==null || state.Notes==null || state.Recent.Count>Settings.MaxRecent || state.Notes.Count>32 ||
                state.Recent.Any(x=>x==null || x.question==null || x.answer==null)) throw new InvalidDataException();
            Prune();
            // A smaller preference is not file corruption. Limit what can be
            // read immediately and persist on the next write to this profile.
            if(Count>Limit){
                state.Recent.RemoveRange(0,Count-Limit);
                state.ContextRounds=Limit;
            }
        }catch(Exception){Failed=true;state=new Data();}
    }
    private void Commit(List<Round> recent,List<string> notes,int? contextRounds=null)
    {
        CheckReadable();
        if(file==null)throw new UserError("请先保存模型设置，再添加记忆。");
        var next=new Data{Recent=recent,Notes=notes,Life=pending??state.Life,ContextRounds=contextRounds??state.ContextRounds,Owner=Path.GetFileName(file)};
        Clean(next);
        try{SettingsStore.WriteProtected(file,next);}
        catch(Exception){throw new UserError("无法保存本机记忆，请检查目录权限。");}
        // Verify changes to the notebook before acknowledging them to the wallpaper.
        // A normal conversation only changes Recent and needs no extra disk read.
        if(notes!=state.Notes && (pending==null || !notes.SequenceEqual(state.Notes))){
            try{
                if(!File.Exists(file) || !SettingsStore.ReadProtected<Data>(file).Notes.SequenceEqual(notes))
                    throw new InvalidDataException();
            }catch(Exception){
                Failed=true;
                throw new UserError("无法核对已写入的长期记忆。请重启扩展后查看，原文件已保留。");
            }
        }
        state=next;LastWrite=DateTime.Now;
    }
    internal void SaveNotes(string text)
    {
        var rows=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim())
            .Where(x=>x.Length>0).GroupBy(Canonical).Select(g=>g.First()).ToList();
        if(rows.Count>32 || rows.Any(x=>x.Length>512) || String.Join("\r\n",rows).Length>4096)
            throw new UserError("最多 32 条记忆，每条 512 字，总计 4096 字。");
        Commit(state.Recent,rows);
    }
    internal List<Turn> History()
    {
        var turns=new List<Turn>();
        int chars=0;
        for(int i=Count-1;i>=0;i--){
            var item=state.Recent[i];
            chars+=item.question.Length+item.answer.Length;
            if(chars>65536)break;
            turns.Add(new Turn(item.question,item.answer,item.continuation));
        }
        turns.Reverse();
        return turns;
    }
    // Move the start every third turn to reuse the same prompt prefix.
    private int Window {get{return state.ContextRounds>=Limit-2 && state.ContextRounds<=Limit ? state.ContextRounds : Limit-2;}}
    private static readonly Regex Earlier=new Regex(
        @"之前|先前|前面|此前|最早|最初|开头|一开始|刚开始|上上|往前|前文|上文|回顾|回忆|还记得|早些|早先|[零一二两三四五六七八九十百千0-9]{1,8}\s*(?:轮|条|句)前|刚刚说过|"+
        @"(?:上|前|第|最近|倒数第?)\s*(?:[零一二两三四五六七八九十百千几0-9]{1,8}|所有|全部)\s*(?:个|次|条|句|轮|段|问)|"+
        @"(?:全部|所有|之前的|完整|整个)(?:的)?(?:对话|聊天|上下文|记录)|\b(?:earlier|previously|first (?:question|message)|at the start|few turns ago|so far)\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal List<Turn> HistoryFor(string input)
    {
        var all=History();
        if(all.Count<=Window || Count<Limit || Earlier.IsMatch(input) || MemoryTools.Personal(input))return all;
        return all.GetRange(all.Count-Window,Window);
    }
    internal void RememberRound(string question,string answer,string continuation=null)
    {
        var rounds=state.Recent.Skip(Math.Max(0,Count+1-Limit)).ToList();
        rounds.Add(new Round{question=question,answer=answer,continuation=continuation});
        // Advance only as part of a successful, durable write. Reopening,
        // cancellation, failed requests and edits to notes leave it alone.
        int next=Count<Limit-1?0:Count==Limit-1?Limit:Window==Limit?Limit-2:Window+1;
        Track(question,rounds,next);
        // The private protocol payload is never saved. Retain only complete
        // recent continuations within one provider-sized budget in RAM.
        int remaining=262144;
        for(int i=rounds.Count-1;i>=0;i--){
            var item=rounds[i];
            if(item.continuation==null)continue;
            remaining-=item.continuation.Length;
            if(remaining<0)item.continuation=null;
        }
    }
    internal void ClearRecent(){if(file!=null)EraseRecent();}
    internal static void ForgetProfiles(SettingsStore store)
    {
        if(!Directory.Exists(store.Folder))return;
        foreach(var path in Directory.EnumerateFiles(store.Folder,"memory-*.dat"))
            if(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),@"\Amemory-[A-F0-9]{64}\.dat\z")) File.Delete(path);
    }
    internal static string Argument(string value,params string[] prefixes)
    {
        foreach(string word in prefixes)
            if(value.StartsWith(word,StringComparison.OrdinalIgnoreCase))
                return value.Substring(word.Length).TrimStart(' ', '　',':','：',',','，','\r','\n','\t').TrimEnd();
        return null;
    }
    private const string WriteVerb=@"(?:记住|记下来|(?:写入|存入|记入|存到|记到|保存到|记录到|加入)(?:我的|你的)?长期记忆(?:中|里)?)";
    private static string Instruction(string input)
    {
        return Regex.Replace(input.Trim(),@"\A(?:(?i:fairy)[，,：:\s]*)?(?:(?:请|麻烦)你?\s*)?(?:(?:帮我|给我)\s*)?","");
    }
    private static string Bare(string text){return text.TrimEnd('。','！','!','？','?',' ', '　');}
    private static bool ReadRequest(string text)
    {
        return Regex.IsMatch(Bare(text),@"\A(?:/记忆|我的记忆|长期记忆|"+
            @"(?:查看|读取|读出|读|显示|列出|查询|看看)(?:一下)?\s*(?:我的|你的)?(?:所有|全部)?(?:长期)?记忆(?:列表|内容)?|"+
            @"你?都?记住了什么|(?:你的)?长期记忆[里中]有什么)(?:吧|呢)?\z");
    }
    private static string WriteRequest(string text)
    {
        // Match only direct instructions. Keep punctuation inside a directly supplied note.
        if(text.StartsWith("/记住"))return Argument(text,"/记住");
        if(Regex.IsMatch(text,@"(?:[?？]|(?:吗|么|呢)[。！!]?)\z|\A记住(?:了|吗|的|没|过|什么)"))return null;
        var prefix=Regex.Match(text,@"\A"+WriteVerb+@"(?:一下)?[，,：:\s]*");
        if(prefix.Success)return text.Substring(prefix.Length).Trim();
        var end=Regex.Match(Bare(text),@"(?:请你?)?(?:帮我|给我)?"+WriteVerb+@"(?:一下)?吧?\z");
        if(!end.Success || end.Index<1)return null;
        string subject=text.Substring(0,end.Index).TrimEnd();
        if(Regex.IsMatch(subject,@"(?:不[要用必想能]|不需要|无需|没有|无法|没法|勿|别|不要再|别再)\z"))return null;
        if(subject.StartsWith("把") || subject.StartsWith("将"))subject=subject.Substring(1);
        else if(!Regex.IsMatch(subject,@"[，,。！!]\z") || !Regex.IsMatch(end.Value,@"\A(?:请|帮我|给我)"))return null;
        return subject.TrimEnd('，',',').Trim();
    }
    private static bool Previous(string note)
    {
        return Regex.IsMatch(Bare(note),@"\A(?:(?:我?(?:刚才|刚刚|刚|之前)|(?:刚才|刚刚|之前)我)(?:说|发|输入)过?的"+
            @"[那这]?一?(?:句话|条消息|段话|内容|话|消息)?|(?:我的?)?上一?[句条段](?:话|消息|内容|提问)?|"+
            @"刚才那[句段]话)吧?\z");
    }
    private void CheckReadable()
    {
        if(Failed)throw new UserError("原记忆文件无法读取，已保留原文件。");
    }
    internal string[] ReadNotes()
    {
        CheckReadable();
        Prune();LastRead=DateTime.Now;return state.Notes.ToArray();
    }
    internal string PreviousUser()
    {
        CheckReadable();
        if(Count==0)throw new UserError("没有上一轮对话，请直接输入「记住」和要保存的内容。");
        string note=state.Recent[Count-1].question;
        // Older versions may have sent an unrecognised command to the model.
        string prior=Instruction(note);
        if(ReadRequest(prior) || WriteRequest(prior)!=null)
            throw new UserError("上一句是记忆指令，请直接输入「记住」和要保存的内容。");
        return note;
    }
    // Both entry points share normalization, limits, deduplication and verified storage.
    // Tool arguments are literal data and are never reinterpreted as commands.
    internal int StoreNote(string text,out bool added)
    {
        CheckReadable();
        string note=Regex.Replace(text,@"[\r\n]+"," ").Trim();
        if(note=="")throw new UserError("在「记住」后面写下希望我保留的内容。");
        if(note.Length>512)throw new UserError("单条记忆最多 512 字，请缩短后再保存。");
        Prune();int n=state.Notes.FindIndex(x=>Canonical(x)==Canonical(note));
        added=n<0;
        if(!added)return n+1;
        SaveNotes(Notes+"\r\n"+note);
        return NoteCount;
    }
    // Only the local user's explicit input can edit the notebook. Neither
    // assistant output nor search results are interpreted as commands.
    internal string Command(string input)
    {
        Prune();string text=Instruction(input);
        if(ReadRequest(text)){
            var rows=ReadNotes();
            return rows.Length==0?"目前没有长期记忆。用「记住…」添加一条。":String.Join("\n",rows.Select((x,i)=>(i+1)+"．"+x));
        }
        string note=WriteRequest(text);
        if(note!=null){
            CheckReadable();
            if(Regex.IsMatch(Bare(note),@"\A(?:你(?:刚才|刚刚|刚|之前)?(?:说|发|回答)的|你的?上一[句条段])"))
                return "我只能自动提取你上一轮说的话。请直接输入「记住」和要保存的内容。";
            if(Previous(note)){
                try{note=PreviousUser();}catch(UserError e){return e.Message;}
            }
            if(note=="")return "在「记住」后面写下希望我保留的内容。";
            bool added;
            int n=StoreNote(note,out added);
            return added?"记住了，已写入第 "+n+" 条长期记忆。":"这条我已经记住了。";
        }
        string remove=Argument(text,"/忘记","忘记");
        if(remove!=null){
            CheckReadable();
            int n;
            if(!Int32.TryParse(remove,out n))n=state.Notes.IndexOf(remove)+1;
            if(n<1 || n>NoteCount)return "请用「查看记忆」核对序号，再输入「忘记 1」等指令。";
            var next=state.Notes.ToList();next.RemoveAt(n-1);
            Commit(state.Recent,next);
            return "已删除第 "+n+" 条长期记忆。";
        }
        return null;
    }
}
