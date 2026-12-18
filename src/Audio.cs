using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class Audio
{
    internal static IEnumerable<string> Voices()
    {
        using (var engine = new SpeechSynthesizer())
            return engine.GetInstalledVoices().Where(v => v.Enabled)
                .OrderByDescending(v => v.VoiceInfo.Culture.Name == "zh-CN")
                .ThenByDescending(v => v.VoiceInfo.Culture.TwoLetterISOLanguageName == "zh")
                .Select(v => v.VoiceInfo.Name).ToArray();
    }
    internal static byte[] Synthesize(string voice, string text, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (String.IsNullOrEmpty(voice)) voice = Voices().FirstOrDefault();
        if (String.IsNullOrEmpty(voice)) throw new UserError("未找到可用的 Windows 语音。");
        using (var engine = new SpeechSynthesizer())
        using (var stream = new MemoryStream()) {
            engine.SelectVoice(voice);
            engine.SetOutputToWaveStream(stream);
            using (token.Register(engine.SpeakAsyncCancelAll)) {
                token.ThrowIfCancellationRequested();
                engine.Speak(text);
            }
            token.ThrowIfCancellationRequested();
            engine.SetOutputToNull();
            return stream.ToArray();
        }
    }
    // Some streaming WAV encoders cannot know the final RIFF or data length.
    internal static PcmClip CheckWave(byte[] wave)
    {
        const string invalid = "请将合成服务的输出设为 PCM WAV 音频。";
        if (wave == null || wave.Length < 46 || Encoding.ASCII.GetString(wave,0,4) != "RIFF"
            || Encoding.ASCII.GetString(wave,8,4) != "WAVE") throw new UserError(invalid);
        bool format = false;
        int channels=0,rate=0;
        for (int pos=12; pos <= wave.Length-8;) {
            string id = Encoding.ASCII.GetString(wave,pos,4);
            uint size = BitConverter.ToUInt32(wave,pos+4);
            pos += 8;
            if (id == "data" && format && wave.Length-pos >= 2) {
                bool streaming=size==0 || size==UInt32.MaxValue || size==Int32.MaxValue;
                if(!streaming && size>wave.Length-pos)throw new UserError("合成音频不完整，已停止朗读。");
                int count=streaming?wave.Length-pos:(int)size;
                if(count%(channels*2)!=0)throw new UserError("合成音频不完整，已停止朗读。");
                if (count < channels*2) throw new UserError(invalid);
                BitConverter.GetBytes(wave.Length-8).CopyTo(wave,4);
                BitConverter.GetBytes(count).CopyTo(wave,pos-4);
                return new PcmClip(wave,pos,count,rate,channels);
            }
            if (size > wave.Length-pos) break;
            if (id == "fmt " && size >= 16) {
                channels = BitConverter.ToUInt16(wave,pos+2);
                rate = BitConverter.ToInt32(wave,pos+4);
                format = BitConverter.ToUInt16(wave,pos) == 1 && channels >= 1 && channels <= 2
                    && rate >= 8000 && rate <= 192000 && BitConverter.ToUInt16(wave,pos+14) == 16;
            }
            pos += (int)size + (int)(size%2);
        }
        throw new UserError(invalid);
    }
}

internal sealed class SpeechQueue : IDisposable
{
    private sealed class Sentence {
        internal int Id,From;
        internal string Text,Mood;
    }
    private readonly BlockingCollection<Sentence> sentences = new BlockingCollection<Sentence>();
    private readonly CancellationTokenSource source;
    private readonly StringBuilder pending = new StringBuilder();
    private readonly Settings settings;
    private readonly Action<PcmClip,CancellationToken,Action<int>> output;
    private int count,offset;
    private bool boundary;
    private const string Trailing="。！？!?…，、；：,.;:」』”’）》】〕〉］)]}～";
    private volatile bool stopped;
    internal volatile SpeechCue Current;
    internal readonly Task Completion;
    internal string Error { get; private set; }

    private readonly bool greeting,openingLine;
    internal volatile bool Paused;
    internal volatile string Emotion;
    private readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
    internal SpeechQueue(Settings profile,CancellationToken token,Action<PcmClip,CancellationToken,Action<int>> play=null,bool opening=false)
    {
        settings=profile;openingLine=opening;
        VoiceDesk.Sound=-1;
        greeting=opening && profile.Contact!=null && profile.Mode==OutputMode.CosyVoice3;
        output=play??((clip,ct,progress)=>Playback.PlayControlled(clip,ct,progress,()=>Paused));
        source=CancellationTokenSource.CreateLinkedTokenSource(token);
        Completion=Task.Run((Func<Task>)Run);
    }
    internal void Feed(string piece)
    {
        if (stopped) return;
        if(greeting){pending.Append(piece);return;}
        foreach (var ch in piece) {
            // The next delta may be the closing half of 「…？」. Decide
            // before the first *new* character, even across SSE packets.
            if(boundary){
                bool trailer=Trailing.IndexOf(ch)>=0 ||
                    ((ch=='"' || ch=='\'') && pending.ToString().Count(c=>c==ch)%2==1);
                if(trailer && pending.Length<220){pending.Append(ch);continue;}
                Flush();
            }
            pending.Append(ch);
            bool clause=settings.Mode==OutputMode.CosyVoice3 && pending.Length>=(count==0?10:16) && "，；：".IndexOf(ch)>=0;
            boundary=clause || "。！？!?\n…".IndexOf(ch)>=0 || (pending.Length>=50 && "，,；;、 ".IndexOf(ch)>=0)
                || (ch == '.' && pending.Length >= 4 && !Char.IsDigit(pending[pending.Length-2]))
                || (pending.Length>=180 && !Char.IsHighSurrogate(ch) && "「『“‘《（【".IndexOf(ch)<0);
        }
    }
    private void Flush()
    {
        string raw=pending.ToString(),sentence=raw.Trim();
        pending.Clear();boundary=false;
        int start=offset;
        offset+=raw.Length;
        if (stopped || sentence.Length == 0 || !sentence.Any(Char.IsLetterOrDigit)) return;
        // Keep offsets across separately streamed chunks, whitespace and duplicate lines.
        if (++count <= 48) sentences.Add(new Sentence{Id=count,Text=sentence,Mood=VoiceDesk.Mood(sentence,Emotion),From=start+raw.IndexOf(sentence,StringComparison.Ordinal)});
        else if (count == 49) Error="较长的回复仅朗读前 48 段。";
    }
    internal void Finish()
    {
        if (!stopped) Flush();
        sentences.CompleteAdding();
    }
    private async Task<PcmClip> Synthesize(string sentence,CancellationToken token)
    {
        return await VoiceDesk.Synthesize(settings,sentence,openingLine,token).ConfigureAwait(false);
    }
    private void Play(Sentence sentence,PcmClip clip,CancellationToken token)
    {
        try {
            token.ThrowIfCancellationRequested();
            while(Paused){token.ThrowIfCancellationRequested();token.WaitHandle.WaitOne(25);}
            clip=VoiceDesk.Shape(clip,sentence.Mood,sentence.Id,token);
            var cue=new SpeechCue(sentence.Id,sentence.From,sentence.Text,clip);
            output(clip,token,frames=>{
                if(!token.IsCancellationRequested && cue.Advance(frames) && Current!=cue){Current=cue;if(sentence.Id==1)VoiceDesk.Sound=(int)clock.ElapsedMilliseconds;}
            });
            cue.Finished=true;
        } catch(Exception ex) {
            Fail(ex);
            Stop();
        }
    }
    private void Fail(Exception ex)
    {
        if (!source.IsCancellationRequested)
            Error=ex is UserError ? ex.Message : "朗读失败，请检查音色和播放设备。";
    }
    private async Task Run()
    {
        var token=source.Token;
        Task playing=Task.FromResult(0);
        try {
            if(settings.Mode==OutputMode.CosyVoice3 && !greeting)
                await CosyVoice.WarmUp(settings,token).ConfigureAwait(false);
            if(greeting)
                await CallerVoice.Prepare(settings,token).ConfigureAwait(false);
            foreach (var sentence in sentences.GetConsumingEnumerable(token)) {
                token.ThrowIfCancellationRequested();
                // Overlap at most one synthesis with local playback. HTTP
                // providers retain sequential requests, including on cancel.
                while(Paused){token.ThrowIfCancellationRequested();token.WaitHandle.WaitOne(25);}
                var clip=await Synthesize(sentence.Text,token).ConfigureAwait(false);
                await playing.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if(settings.Mode==OutputMode.CosyVoice3 || settings.Mode==OutputMode.Windows || settings.Mode==OutputMode.Fish)
                    playing=Task.Run(()=>Play(sentence,clip,token));
                else Play(sentence,clip,token);
            }
        } catch(Exception ex) { Fail(ex); }
        await playing.ConfigureAwait(false);
        stopped=true;
    }
    internal void Stop()
    {
        stopped=true;
        source.Cancel();
    }
    public void Dispose()
    {
        Stop();
        Completion.ContinueWith(t => { sentences.Dispose(); source.Dispose(); },TaskScheduler.Default);
    }
}
