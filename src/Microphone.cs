using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// One bounded, memory-only capture. No hooks or background microphone service.
internal sealed class Microphone : IDisposable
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
    [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr handle, uint id, ref Format format, IntPtr callback, IntPtr instance, uint options);
    [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr handle,IntPtr header,int size);
    [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr handle,IntPtr header,int size);
    [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr handle);
    [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr handle);
    [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr handle,IntPtr header,int size);
    [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr handle);
    private readonly int size = Marshal.SizeOf(typeof(Header));
    private IntPtr handle, header, data;
    private bool prepared;
    private const int bytesPerSecond = 32000, capacity = 30*bytesPerSecond;

    private static void Check(int result)
    {
        if (result != 0) throw new UserError("麦克风不可用，请检查设备及 Windows 麦克风权限。");
    }
    internal Microphone()
    {
        var format = new Format {tag=1,channels=1,rate=16000,bytesPerSecond=bytesPerSecond,align=2,bits=16};
        try {
            Check(waveInOpen(out handle,UInt32.MaxValue,ref format,IntPtr.Zero,IntPtr.Zero,0));
            data = Marshal.AllocHGlobal(capacity);
            header = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new Header{data=data,length=capacity},header,false);
            Check(waveInPrepareHeader(handle,header,size));
            prepared = true;
            Check(waveInAddBuffer(handle,header,size));
            Check(waveInStart(handle));
        } catch { Dispose(); throw; }
    }
    internal byte[] Finish()
    {
        Check(waveInReset(handle));
        int length = (int)((Header)Marshal.PtrToStructure(header,typeof(Header))).recorded;
        if (length < bytesPerSecond/4 || length > capacity) throw new UserError("录音太短，请按住说话。");
        var pcm = new byte[length];
        Marshal.Copy(data,pcm,0,length);
        try { return Pack(pcm); }
        finally { Array.Clear(pcm,0,pcm.Length); }
    }
    internal static byte[] Pack(byte[] pcm)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream)) {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(pcm.Length+36);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(16000); writer.Write(bytesPerSecond); writer.Write((short)2); writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(pcm.Length); writer.Write(pcm);
            return stream.ToArray();
        }
    }
    public void Dispose()
    {
        if (handle != IntPtr.Zero) {
            waveInReset(handle);
            if (prepared) waveInUnprepareHeader(handle,header,size);
            waveInClose(handle);
            handle = IntPtr.Zero;
        }
        if (header != IntPtr.Zero) { Marshal.FreeHGlobal(header); header = IntPtr.Zero; }
        if (data != IntPtr.Zero) { Marshal.FreeHGlobal(data); data = IntPtr.Zero; }
    }
}
