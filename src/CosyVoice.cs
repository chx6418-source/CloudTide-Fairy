using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// One private local worker. Only the bundled script is passed to Python.
// Requests travel over stdin, never via arguments, files or an HTTP listener.
internal static class CosyVoice
{
    private static readonly object sync = new object();
    private static readonly SemaphoreSlim queue = new SemaphoreSlim(1,1);
    private static Process worker;
    private static string root;
    private static Timer idle;
    private static CancellationTokenSource preparing;
    private static bool ready;
    internal static bool Preparing {get{lock(sync)return preparing!=null;}}
    internal static bool ReadyFor(string folder)
    {
        lock(sync)return worker!=null && ready && root==folder && !worker.HasExited;
    }

    private static void ResetIdle(bool keep)
    {
        if(idle!=null){idle.Dispose();idle=null;}
        if(keep)return;
        Timer timer=null;
        timer=new Timer(_=>{lock(sync)if(idle==timer)CloseWorker();},null,VoiceDesk.Economy?60000:300000,Timeout.Infinite);
        idle=timer;
    }

    // Run one local inference to initialize the model, speaker and CUDA kernels.
    // Nothing is queued for playback. A concurrent real utterance waits on the
    // same semaphore, so stopping that utterance can't cancel the shared load.
    internal static void Prepare(Settings settings)
    {
        if(settings.Mode!=OutputMode.CosyVoice3)return;
        lock(sync){
            if(preparing!=null)return;
            if(worker!=null && !worker.HasExited && root==settings.CosyVoiceRoot){
                if(ready)ResetIdle(settings.KeepCosyReady && !VoiceDesk.Economy);
                return;
            }
            var request=preparing=new CancellationTokenSource();
            Task.Run(async ()=>{
                try{
                    await Speak(settings,"你好。",request.Token).ConfigureAwait(false);
                }catch(OperationCanceledException){}
                catch(UserError){ /* A real utterance retries and reports an actionable error. */ }
                finally{
                    lock(sync)if(preparing==request)preparing=null;
                    request.Dispose();
                }
            });
        }
    }

    internal static ProcessStartInfo Script(string folder,string resource)
    {
        string python = Path.Combine(folder,@".venv\Scripts\python.exe");
        if (!File.Exists(python) || !File.Exists(Path.Combine(folder,"local_frontend.py")))
            throw new UserError("请检查 CosyVoice3 目录中的 .venv 和 local_frontend.py。");
        if (!Directory.Exists(Path.Combine(folder,@"CosyVoice\pretrained_models\Fun-CosyVoice3-0.5B")))
            throw new UserError("未找到本机 Fun-CosyVoice3-0.5B 模型。");
        string code;
        using (var stream = typeof(CosyVoice).Assembly.GetManifestResourceStream(resource))
        using (var reader = new StreamReader(stream,Encoding.UTF8)) code = reader.ReadToEnd();
        return new ProcessStartInfo {
            FileName=python, WorkingDirectory=folder, UseShellExecute=false, CreateNoWindow=true,
            Arguments="-I -B -u -X utf8 -c \"" + code.Replace("\"","\\\"") + "\"",
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
        };
    }
    private static Process Start(string folder)
    {
        var child = Process.Start(Script(folder,"Fairy.Cosy"));
        child.BeginErrorReadLine();
        return child;
    }

    private static byte[] Request(Process child, string text,PhoneContact contact,CallerVoice.Prepared plan)
    {
        object payload=text;
        if(contact!=null){
            contact.CheckReference(true);
            if(plan==null || plan.Key!=CallerVoice.Key(contact))throw new UserError("参考音已更换，请重新试听。");
            payload=new { text=text, wav=contact.VoiceFiles[plan.Index], transcript=plan.Prompt(contact),
                start=plan.Start, frames=plan.Frames, rate=plan.Rate };
        }
        byte[] line = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(payload)+"\n");
        var input = child.StandardInput.BaseStream;
        input.Write(line,0,line.Length);
        input.Flush();
        using (var reply = new BinaryReader(child.StandardOutput.BaseStream,Encoding.UTF8,true)) {
            int size=reply.ReadInt32();
            if(text==null && size==0)return null; // Warm-up acknowledged, no audio.
            switch (size) {
                case -5: throw new UserError("角色参考音不可用，请核对 WAV 和原话。");
                case -1: throw new UserError("请检查 default_voice.json 中的参考音文件和文本。");
                case -2: throw new UserError("CosyVoice3 未找到可用的 CUDA 显卡。");
                case -3: throw new UserError("CosyVoice3 加载失败，请检查本机模型、依赖和显存。");
                case -4: throw new UserError("CosyVoice3 未能合成这段文字。");
            }
            if (size<46 || size>16*1024*1024) throw new UserError("CosyVoice3 音频长度异常。");
            byte[] wave=reply.ReadBytes(size);
            if (wave.Length!=size) throw new EndOfStreamException();
            return wave;
        }
    }

    internal static void Stop()
    {
        lock (sync) {
            if(preparing!=null){preparing.Cancel();preparing=null;}
            CloseWorker();
        }
    }
    private static void CloseWorker()
    {
        ready=false;
        if(idle!=null){idle.Dispose();idle=null;}
        if(worker==null)return;
        // The worker watches the input pipe even while GPU inference is active.
        try{worker.StandardInput.Close();}catch(IOException){}
        worker.Dispose();
        worker=null;
    }

    internal static Task WarmUp(Settings settings,CancellationToken token)
    {
        return Speak(settings,null,token);
    }
    internal static async Task<byte[]> Speak(Settings settings,string text,CancellationToken token,bool greeting=false)
    {
        settings.ValidateSpeech();
        var plan=await CallerVoice.Prepare(settings,token).ConfigureAwait(false);
        greeting=greeting && plan!=null && text==settings.Contact.Greeting;
        if(greeting){
            var cached=CallerVoice.CachedGreeting(settings,plan);
            if(cached!=null)return cached;
        }
        await queue.WaitAsync(token).ConfigureAwait(false);
        Process child=null;
        try {
            // A dial can be queued behind the wake-time preparation of the
            // same welcome. Reuse that result instead of rendering it twice.
            if(greeting){
                var saved=CallerVoice.Read(settings.Owner,settings.Contact);
                if(saved!=null && saved.Key==plan.Key){
                    var clip=CallerVoice.CachedGreeting(settings,saved);
                    if(clip!=null)return clip;
                }
            }
            lock (sync) {
                token.ThrowIfCancellationRequested();
                if (idle!=null) { idle.Dispose(); idle=null; }
                if (worker==null || worker.HasExited || root!=settings.CosyVoiceRoot) {
                    CloseWorker();
                    root=settings.CosyVoiceRoot;
                    worker=Start(root);
                }
                ready=false;
                child=worker;
            }
            var task=Task.Run(()=>Request(child,text,settings.Contact,plan));
            using (var delay=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                if (await Task.WhenAny(task,Task.Delay(120000,delay.Token)).ConfigureAwait(false)!=task) {
                    ObserveError(task);
                    token.ThrowIfCancellationRequested();
                    throw new UserError("CosyVoice3 合成超时，请检查显存和模型目录。");
                }
                delay.Cancel();
            }
            byte[] result=await task.ConfigureAwait(false);
            if(greeting)CallerVoice.StoreGreeting(settings,plan,result,token);
            lock (sync) {
                if(worker==child){
                    ready=true;
                    ResetIdle(settings.KeepCosyReady && !VoiceDesk.Economy);
                }
            }
            return result;
        } catch (Exception ex) {
            lock(sync)if(child!=null && child==worker)CloseWorker();
            token.ThrowIfCancellationRequested();
            if (ex is UserError) throw;
            throw new UserError("本机 CosyVoice3 启动或通信失败，请检查安装目录。");
        } finally { queue.Release(); }
    }
    private static void ObserveError(Task pending)
    {
        pending.ContinueWith(t=>GC.KeepAlive(t.Exception),TaskContinuationOptions.OnlyOnFaulted);
    }
}
