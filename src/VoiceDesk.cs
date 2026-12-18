using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// All timing and counts come from the local process. Never log the text,
// voice ID, endpoint or name of a contact in diagnostic data.
internal static class VoiceDesk {
    internal sealed class Counts {public string Day="";public int Requests=0,Syntheses=0,Hits=0;}
    private static readonly object gate=new object();
    private static string path;
    private static Counts totals=new Counts();
    private static bool changed;
    internal static volatile int First=-1,Sound=-1;
    internal static volatile bool Economy=false,Emotion=true;
    internal static void Load(string folder){
        lock(gate){
            path=Path.Combine(folder,"activity.dat");
            try{totals=SettingsStore.ReadProtected<Counts>(path);}catch{totals=new Counts();}
            changed=false;
        }
    }
    private static void Today(){
        string day=DateTime.Today.ToString("yyyyMMdd");
        if(totals.Day!=day)totals=new Counts{Day=day};
    }
    internal static void Count(int kind){
        lock(gate){Today();if(kind==0)totals.Requests++;if(kind==1)totals.Syntheses++;if(kind==2)totals.Hits++;changed=true;}
    }
    internal static void Flush(){
        lock(gate)if(changed && path!=null){
            try{SettingsStore.WriteProtected(path,totals);changed=false;}catch(IOException){}catch(UnauthorizedAccessException){}catch(CryptographicException){}
        }
    }
    internal static string Summary(){
        lock(gate){Today();return totals.Requests+" 次模型请求    "+totals.Syntheses+" 段合成    "+totals.Hits+" 次语音复用";}
    }
    internal static readonly string[] Lines={"主人，我在。","正在为您查询。","稍等一下。","已经处理好了。","欢迎回来，主人。","对方暂时无法接听。"};
    internal sealed class Saved {public string Hash="",Audio="";}
    private static string Key(Settings s,string text){
        string signature=String.Join("\n","daily1",s.Mode.ToString(),s.VoiceName,s.SpeechUrl,s.SpeechKey,s.SpeechModel,s.SpeechVoice,
            s.FishLocal.ToString(),s.FishKey,s.FishVoice,s.FishLocalKey,s.FishLocalVoice,s.FishServer,s.LocalUrl,s.LocalOptions,s.CosyVoiceRoot,
            s.Mode==OutputMode.CosyVoice3 && !String.IsNullOrEmpty(s.CosyVoiceRoot)?File.GetLastWriteTimeUtc(Path.Combine(s.CosyVoiceRoot,"default_voice.json")).Ticks.ToString():"",
            s.Contact==null?"":CallerVoice.Key(s.Contact)+"\n"+s.Contact.CorrectionKey+"\n"+s.Contact.Correction,text);
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(signature))).Replace("-","");
    }
    private static string Slot(Settings s,string text,bool opening){
        if(s.Owner==null || s.Mode==OutputMode.Silent)return null;
        int i=Array.IndexOf(Lines,text);
        if(s.Contact==null)return i<0?null:Path.Combine(s.Owner.Folder,"phrase-"+i+".dat");
        var p=s.Contact;
        if(!opening||p.Greeting!=text||!PhoneContact.ValidId(p.Id)||s.Mode==OutputMode.CosyVoice3)return null;
        return Path.Combine(s.Owner.Folder,"phrase-"+p.SpeakerKey+".dat");
    }
    internal static bool Cached(Settings s,string text){
        var file=Slot(s,text,false);
        try{return file!=null && File.Exists(file) && SettingsStore.ReadProtected<Saved>(file).Hash==Key(s,text);}catch{return false;}
    }
    internal static async Task<PcmClip> Synthesize(Settings s,string text,bool opening,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        var file=Slot(s,text,opening);
        string signature=file==null?"":Key(s,text);
        if(file!=null && File.Exists(file)){
            try{
                var saved=SettingsStore.ReadProtected<Saved>(file);
                if(signature==saved.Hash){
                    var audio=Audio.CheckWave(Convert.FromBase64String(saved.Audio));
                    Count(2);return audio;
                }
            }catch(Exception){ /* disposable cache */ }
        }
        byte[] wave;
        if(s.Mode==OutputMode.Windows)wave=Audio.Synthesize(s.VoiceName,text,cancel);
        else if(s.Mode==OutputMode.CosyVoice3)wave=await CosyVoice.Speak(s,text,cancel,opening).ConfigureAwait(false);
        else wave=await Provider.Speak(s,text,cancel).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        var clip=Audio.CheckWave(wave);Count(1);
        if(file!=null && wave.Length<=1800000){
            try{SettingsStore.WriteProtected(file,new Saved{Hash=signature,Audio=Convert.ToBase64String(wave)});}catch(Exception){}
        }
        return clip;
    }
    internal static string Mood(string text,string cue){
        if(!Emotion)return "";
        if(!String.IsNullOrEmpty(cue)&&cue!="calm")return cue;
        if(text.Contains("晚安")||text.Contains("困了"))return "sleepy";
        if(text.Contains("没关系")||text.Contains("慢慢")||text.Contains("辛苦"))return "gentle";
        if(text.Contains("唉")||text.Contains("好吧"))return "sigh";
        if(text.Contains("太好了")||text.Contains("开心"))return "joy";
        if(text.IndexOfAny(new[]{'？','?'})>=0)return "curious";
        if(text.IndexOfAny(new[]{'！','!'})>=0)return "surprise";
        return "";
    }
    // Conservative PCM timing fallback, compatible with every 16-bit source.
    // Apply it before constructing the cue, so audio and captions share one clock.
    internal static PcmClip Shape(PcmClip clip,string mood,int id,CancellationToken token){
        double rate=1;int gain=100,gap=0;
        switch(mood){
            case "joy":rate=1.036;break;
            case "serious":rate=.985;gap=120;break;
            case "curious":gap=105;rate=1.013;break;
            case "sigh":gap=180;rate=.97;gain=93;break;
            case "gentle":case "warm":rate=.976;gain=94;gap=88;break;
            case "surprise":rate=1.044;gap=50;break;
            case "sleepy":rate=.95;gain=80;gap=165;break;
            default:return clip;
        }
        if(id>1 && gap>0 && token.WaitHandle.WaitOne(gap))token.ThrowIfCancellationRequested();
        var c=Playback.WithGain(clip,gain);
        return new PcmClip(c.Data,c.Offset,c.Frames*c.Align,Math.Min(96000,Math.Max(8000,(int)Math.Round(c.Rate*rate))),c.Align/2);
    }
}