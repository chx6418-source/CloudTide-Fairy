using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// One DPAPI file per opted-in caller. No API secrets, raw reference audio or
// conversation text in this cache. The only rendered audio is the fixed greeting.
internal static class CallerVoice
{
    internal sealed class Prepared
    {
        public string Key="",Text="",GreetingKey="",Greeting="",error="";
        public int Index=0,Start=0,Frames=0,Rate=0;
        internal string Prompt(PhoneContact person)
        {
            return person.NeedsAnalysis && Key==person.CorrectionKey && !String.IsNullOrWhiteSpace(person.Correction)
                ?person.Correction:Text;
        }
    }
    private static readonly SemaphoreSlim analysis=new SemaphoreSlim(1,1);
    private static readonly object writing=new object();
    private static string Digest(string s)
    {
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","");
    }
    private static string CachePath(SettingsStore store,string id)
    {
        if(store==null || (!PhoneContact.ValidId(id) && id!="sunbringer-1" && id!="sunbringer-2"))return null;
        return Path.Combine(store.Folder,"caller-"+id+".dat");
    }
    internal static void Remove(SettingsStore store,PhoneContact person)
    {
        string file=CachePath(store,person.SpeakerKey);
        if(file!=null)lock(writing)File.Delete(file);
    }
    internal static void ClearAll(SettingsStore store)
    {
        if(!Directory.Exists(store.Folder))return;
        lock(writing)foreach(string file in Directory.GetFiles(store.Folder,"caller-*.dat")){
            string name=Path.GetFileNameWithoutExtension(file);
            if(CachePath(store,name.Substring(7))==file)File.Delete(file);
        }
    }
    private static string Stamp(string path)
    {
        try{
            var f=new FileInfo(path);
            if(f.Exists)return path+"|"+f.Length+"|"+f.LastWriteTimeUtc.Ticks;
        }catch(Exception){}
        return path+"|missing";
    }
    internal static string Key(PhoneContact person)
    {
        if(!person.LocalVoice)return "";
        return Digest("reference2\n"+person.SpeakerKey+"\n"+person.Voice+"\n"+
            (person.Voice=="auto"?"":person.Transcript)+"\n"+String.Join("\n",person.VoiceFiles.Select(Stamp)));
    }
    private static string GreetingKey(Settings profile,Prepared v)
    {
        return Digest("greeting2\n"+v.Key+"\n"+v.Prompt(profile.Contact)+"\n"+
            profile.CosyVoiceRoot+"\n"+profile.Contact.Greeting);
    }
    internal static Prepared Read(SettingsStore store,PhoneContact person)
    {
        string file=CachePath(store,person.SpeakerKey);
        if(!person.LocalVoice || file==null || !File.Exists(file))return null;
        try{
            var plan=SettingsStore.ReadProtected<Prepared>(file);
            if(plan.Key==Key(person) && !String.IsNullOrWhiteSpace(plan.Text) &&
               plan.Index>=0 && plan.Index<person.VoiceFiles.Length)return plan;
        }catch(Exception){ /* The file is disposable. Rebuild on next use. */ }
        return null;
    }
    private static void Write(Settings profile,Prepared plan,CancellationToken token)
    {
        string file=CachePath(profile.Owner,profile.Contact.SpeakerKey);
        if(file==null)return;
        lock(writing){
            token.ThrowIfCancellationRequested();
            if(plan.Key!=Key(profile.Contact))return;
            try{SettingsStore.WriteProtected(file,plan);}
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            catch(CryptographicException){}
        }
    }
    internal static byte[] CachedGreeting(Settings profile,Prepared plan)
    {
        if(plan.GreetingKey!=GreetingKey(profile,plan) || String.IsNullOrEmpty(plan.Greeting))return null;
        try{
            var wav=Convert.FromBase64String(plan.Greeting);
            Audio.CheckWave(wav);
            return wav;
        }catch(Exception){return null;}
    }
    internal static void StoreGreeting(Settings profile,Prepared plan,byte[] wav,CancellationToken token)
    {
        if(wav.Length>2600000)return;
        Audio.CheckWave(wav);
        plan.Greeting=Convert.ToBase64String(wav);
        plan.GreetingKey=GreetingKey(profile,plan);
        Write(profile,plan,token);
    }
    internal static async Task<Prepared> Prepare(Settings profile,CancellationToken token)
    {
        var person=profile.Contact;
        if(person==null || !person.LocalVoice)return null;
        // No decoding, encrypted-cache load or ASR per sentence. The source
        // timestamps still invalidate the plan if a WAV was replaced mid-call.
        if(profile.PreparedVoice!=null && profile.PreparedVoice.Key==Key(person))return profile.PreparedVoice;
        profile.ValidateSpeech();
        person.CheckReference(true);
        await analysis.WaitAsync(token).ConfigureAwait(false);
        try{
            token.ThrowIfCancellationRequested();
            var plan=Read(profile.Owner,person);
            if(plan==null){
                string key=Key(person);
                plan=person.NeedsAnalysis?await Task.Run(()=>Recognize(profile,token),token).ConfigureAwait(false)
                    :new Prepared{Text=person.Transcript};
                token.ThrowIfCancellationRequested();
                if(key!=Key(person))throw new UserError("参考音已更换，请重新试听。");
                plan.Key=key;
                Write(profile,plan,token);
            }
            profile.PreparedVoice=plan;
            return plan;
        }finally{analysis.Release();}
    }
    internal static void SavePreview(Settings profile,Prepared plan)
    {
        if(plan.GreetingKey!=GreetingKey(profile,plan)){
            plan.Greeting=plan.GreetingKey="";
        }
        Write(profile,plan,CancellationToken.None);
    }
    // A short-lived CPU process. The model path is explicit. No voice API,
    // microphone permission or CUDA allocation is required for transcription.
    private static Prepared Recognize(Settings profile,CancellationToken token)
    {
        var files=profile.Contact.VoiceFiles;
        string folder=profile.CosyVoiceRoot;
        if(!File.Exists(Path.Combine(folder,@"tools\whisper\base.pt")))
            throw new UserError("未找到本机 Whisper，请指定 WAV 并手填原话。");
        var start=CosyVoice.Script(folder,"Fairy.Reference");
        using(var child=Process.Start(start)){
            child.BeginErrorReadLine();
            var result=child.StandardOutput.ReadToEndAsync();
            using(token.Register(()=>{try{if(!child.HasExited)child.Kill();}catch(Exception){}})){
                try{
                    byte[] data=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(files)+"\n");
                    child.StandardInput.BaseStream.Write(data,0,data.Length);
                    child.StandardInput.Close();
                    if(!child.WaitForExit(90000)){
                        try{child.Kill();}catch(Exception){}
                        throw new UserError("本机识别超时，请换一段较短的参考音。");
                    }
                    token.ThrowIfCancellationRequested();
                    string json=result.GetAwaiter().GetResult();
                    Prepared p=new JavaScriptSerializer().Deserialize<Prepared>(json);
                    if(p!=null && p.error=="audio")throw new UserError("未找到清晰人声，请换用 3～10 秒的单人录音。");
                    if(p!=null && p.error=="unclear")throw new UserError("没听清台词，可指定 WAV 并填写原话。");
                    if(p==null || p.Index<0 || p.Index>=files.Length || String.IsNullOrWhiteSpace(p.Text) ||
                        p.Rate<8000 || p.Rate>192000 || p.Start<0 || p.Frames<=0 || p.Frames>p.Rate*15)
                        throw new UserError("本机识别失败，可指定 WAV 并填写原话。");
                    return p;
                }catch(Exception ex){
                    token.ThrowIfCancellationRequested();
                    if(ex is UserError)throw;
                    throw new UserError("无法准备本机音色，请检查 CosyVoice3 环境。");
                }
            }
        }
    }
}
