using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class PcmClip
{
    internal readonly byte[] Data;
    internal readonly int Offset, Frames, Rate, Align;
    internal PcmClip(byte[] data,int offset,int length,int rate,int channels)
    {
        Data=data; Offset=offset; Align=channels*2; Rate=rate; Frames=length/Align;
    }
}

// Half-open UTF-16 offsets refer to the original reply, not a normalized copy.
// Only the small timing curve survives playback, never the PCM buffer.
internal sealed class SpeechCue
{
    internal readonly int Id, From, To, Duration;
    internal readonly string Text;
    private readonly int rate, bucket, start, end;
    private readonly int[] curve;
    private volatile int position;
    internal volatile bool Finished;

    internal SpeechCue(int id,int from,string text,PcmClip clip)
    {
        Id=id; From=from; To=from+text.Length; Text=text;
        rate=clip.Rate; bucket=Math.Max(1,rate/100);
        Duration=(int)(1000L*clip.Frames/rate);
        // Measure ten-millisecond peaks. Lead-in silence does not reveal the
        // line, and pauses inside a long utterance slow its page progress.
        int n=(clip.Frames+bucket-1)/bucket;
        curve=new int[n+1];
        int peak=0;
        for(int i=0;i<clip.Frames;i++) {
            int index=i/bucket+1;
            for(int j=0;j<clip.Align;j+=2) {
                int value=Math.Abs((int)BitConverter.ToInt16(clip.Data,clip.Offset+i*clip.Align+j));
                if(value>curve[index])curve[index]=value;
                if(value>peak)peak=value;
            }
        }
        int threshold=Math.Max(24,peak/60);
        int left=0,right=n;
        while(left<n && curve[left+1]<threshold)left++;
        while(right>left && curve[right]<threshold)right--;
        if(right<=left) {left=0;right=n;}
        start=Math.Max(0,left-2)*bucket;
        end=Math.Min(clip.Frames,(right+3)*bucket);
        for(int i=1;i<=n;i++){
            int weight=curve[i]>=threshold ? 10 : 1;
            curve[i]=curve[i-1]+((i*bucket>start && (i-1)*bucket<end)?weight:0);
        }
    }

    internal bool Advance(int frames)
    {
        if(frames>position)position=frames;
        return position>0 && position>=start;
    }
    internal double Ratio {
        get {
            int at=position;
            if(at>=end || Finished)return 1;
            int i=Math.Max(0,at/bucket);
            return (curve[i]+(curve[i+1]-curve[i])*(at%bucket)/(double)bucket)/curve[curve.Length-1];
        }
    }
    internal object Snapshot()
    {
        return new {id=Id,from=From,to=To,ms=(int)(1000L*position/rate),
            onset=(int)(1000L*start/rate),duration=Duration,ratio=Ratio};
    }
}

// SoundPlayer only reports completion. Read the output device's actual PCM
// position while a single pinned buffer is playing. No recording or files.
internal static class Playback
{
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    private struct Format {
        internal ushort tag,channels;
        internal uint rate,bytesPerSecond;
        internal ushort align,bits,extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header {
        internal IntPtr data;
        internal uint length,recorded;
        internal UIntPtr user;
        internal uint flags,loops;
        internal IntPtr next;
        internal UIntPtr reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Time { internal uint type,value,padding; }
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr device,uint id,ref Format format,IntPtr callback,IntPtr user,uint flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr device,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr device,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern int waveOutGetPosition(IntPtr device,ref Time time,int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr device,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr device);

    // Data sent to the wallpaper is a short, coarse output envelope only.
    // No access to microphone, other applications or system volume.
    internal static volatile int Gain=100;
    internal static volatile int[] Meter;
    internal static int[] Peaks(PcmClip clip,int cursor)
    {
        int step=Math.Max(1,clip.Rate/100);
        int[] result=new int[14];
        for(int j=0;j<result.Length;j++){
            int begin=cursor+(j-12)*step;
            int end=Math.Min(clip.Frames,begin+step);
            int peak=0;
            for(int f=Math.Max(0,begin);f<end;f++)
                for(int k=0;k<clip.Align;k+=2)
                    peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(clip.Data,clip.Offset+f*clip.Align+k)));
            result[j]=(int)Math.Min(100,Math.Sqrt(peak/24000.0)*100);
        }
        return result;
    }
    internal static PcmClip WithGain(PcmClip original,int gain)
    {
        if(gain==100)return original;
        var samples=new byte[original.Frames*original.Align];
        for(int j=0;j<samples.Length;j+=2){
            int sample=BitConverter.ToInt16(original.Data,original.Offset+j)*gain/100;
            samples[j]=(byte)sample;samples[j+1]=(byte)(sample>>8);
        }
        return new PcmClip(samples,0,samples.Length,original.Rate,original.Align/2);
    }
    [DllImport("winmm.dll")] static extern int waveOutPause(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveOutRestart(IntPtr device);
    private const uint Samples=2, Bytes=4, Milliseconds=1, Done=1, EventCallback=0x50000;
    private static readonly object speaker=new object();
    private static readonly int headerSize=Marshal.SizeOf(typeof(Header)),timeSize=Marshal.SizeOf(typeof(Time));
    private static void Check(int result)
    {
        if(result!=0)throw new UserError("无法播放语音，请检查 Windows 输出设备。");
    }
    private static int Played(IntPtr device,PcmClip clip,Stopwatch fallback)
    {
        var stamp=new Time{type=Samples};
        if(waveOutGetPosition(device,ref stamp,timeSize)==0){
            if(stamp.type==Samples)return (int)stamp.value;
            if(stamp.type==Bytes)return (int)(stamp.value/clip.Align);
            if(stamp.type==Milliseconds)return (int)(stamp.value*(long)clip.Rate/1000);
        }
        return (int)(fallback.ElapsedMilliseconds*clip.Rate/1000);
    }
    internal static void Play(PcmClip clip,CancellationToken token,Action<int> progress)
    {
        PlayControlled(clip,token,progress,null);
    }
    internal static void PlayControlled(PcmClip clip,CancellationToken token,Action<int> progress,Func<bool> paused)
    {
        lock(speaker)
        using(var signal=new AutoResetEvent(false)){
            token.ThrowIfCancellationRequested();
            clip=WithGain(clip,Gain);
            var format=new Format{tag=1,channels=(ushort)(clip.Align/2),bits=16,rate=(uint)clip.Rate,
                align=(ushort)clip.Align,bytesPerSecond=(uint)(clip.Align*clip.Rate)};
            IntPtr device;
            Check(waveOutOpen(out device,UInt32.MaxValue,ref format,signal.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,EventCallback));
            GCHandle data=default(GCHandle),header=default(GCHandle);
            bool prepared=false;
            try {
                data=GCHandle.Alloc(clip.Data,GCHandleType.Pinned);
                var buffer=new Header[1];
                buffer[0].data=IntPtr.Add(data.AddrOfPinnedObject(),clip.Offset);
                buffer[0].length=(uint)(clip.Frames*clip.Align);
                header=GCHandle.Alloc(buffer,GCHandleType.Pinned);
                IntPtr ptr=header.AddrOfPinnedObject();
                Check(waveOutPrepareHeader(device,ptr,headerSize));prepared=true;
                token.ThrowIfCancellationRequested();
                Check(waveOutWrite(device,ptr,headerSize));
                var timer=Stopwatch.StartNew();
                var waits=new WaitHandle[]{signal,token.WaitHandle};
                while((Volatile.Read(ref buffer[0].flags)&Done)==0) {
                    token.ThrowIfCancellationRequested();
                    if(paused!=null && paused()){
                        Check(waveOutPause(device));timer.Stop();Meter=null;
                        while(paused()){token.ThrowIfCancellationRequested();token.WaitHandle.WaitOne(24);}
                        token.ThrowIfCancellationRequested();Check(waveOutRestart(device));timer.Start();
                    }
                    if(timer.ElapsedMilliseconds>clip.Frames*1000L/clip.Rate+5000)
                        throw new UserError("音频设备未响应，已停止朗读。");
                    int cursor=Math.Max(0,Math.Min(clip.Frames,Played(device,clip,timer)));
                    Meter=Peaks(clip,cursor);
                    progress(cursor);
                    WaitHandle.WaitAny(waits,15);
                }
                token.ThrowIfCancellationRequested();
                progress(clip.Frames);
            } finally {
                Meter=null;
                if(prepared) {
                    waveOutReset(device);
                    waveOutUnprepareHeader(device,header.AddrOfPinnedObject(),headerSize);
                }
                waveOutClose(device);
                if(header.IsAllocated)header.Free();
                if(data.IsAllocated)data.Free();
            }
        }
    }
}
