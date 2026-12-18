using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// One bounded, signed command and signed snapshot per loopback connection.
// No passwords, provider URLs or executable operations in this interface.
internal sealed class InputEndpoint : IDisposable
{
    private const int Port = 47383;
    private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, Port);
    private readonly object sync = new object();
    private readonly Dictionary<string,long> recent = new Dictionary<string,long>();
    private readonly Queue<long> requests = new Queue<long>();
    private readonly Func<WallCommand,string> handle;
    private static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    private const int Limit=256*1024;
    private volatile bool closing;
    private bool started;
    private string code;
    private long expires, nextOpen;
    private bool connected;
    private static long Now { get { return (DateTime.UtcNow.Ticks - 621355968000000000L) / 10000L; } }
    private static readonly Regex request=new Regex(@"\A(v3\.([0-9]{13})\.([0-9a-f]{32}))\.([0-9a-f]{64})\z",RegexOptions.CultureInvariant);
    internal InputEndpoint(Func<WallCommand,string> command) { handle=command; }
    internal bool Start()
    {
        lock(sync){
            if(closing)return false;
            if(started)return true;
            try{
                listener.ExclusiveAddressUse=true;
                listener.Start(4);
            }catch(SocketException){
                listener.Stop();
                return false;
            }
            new Thread(Serve) { IsBackground = true, Name = "CT003 input" }.Start();
            started=true;
            return true;
        }
    }
    internal string NewPairing()
    {
        var bytes = new byte[16];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
        lock (sync)
        {
            code = Hex(bytes);
            connected = false;

            nextOpen = 0;
            expires = Now + 300000;
            recent.Clear();
            return code;
        }
    }
    internal void RestorePairing(string trusted)
    {
        if(trusted!=null && !Regex.IsMatch(trusted,@"\A[0-9a-f]{32}\z"))throw new InvalidDataException();
        lock(sync){
            code=trusted;
            connected=false;
            nextOpen=0;
            expires=trusted==null?0:long.MaxValue;
            recent.Clear();
        }
    }
    internal void AwaitFirstUse(string current)
    {
        lock(sync)if(current==code && !connected && Now<expires)expires=long.MaxValue;
    }
    internal bool Expired { get { lock(sync) return Now >= expires; } }
    private static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
    private static byte[] Sign(string key, string text)
    {
        using (var h = new HMACSHA256(Encoding.ASCII.GetBytes(key)))
            return h.ComputeHash(Encoding.UTF8.GetBytes(text));
    }
    private byte[] Process(string body)
    {
        int split=body.IndexOf('\n');
        if(split!=114)return null;
        var m=request.Match(body.Substring(0,split));
        if(!m.Success)return null;
        string message=m.Groups[1].Value,nonce=m.Groups[3].Value,json=body.Substring(split+1),secret;
        long now=Now,timestamp=long.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture);
        lock(sync) {
            if(closing || code==null || now>=expires || Math.Abs(now-timestamp)>10000 || recent.ContainsKey(nonce))return null;
            string actual=Hex(Sign(code,message+"\n"+json)),supplied=m.Groups[4].Value;
            int difference=0;
            for(int i=0;i<actual.Length;i++)difference|=actual[i]^supplied[i];
            if(difference!=0)return null;
            foreach(var id in new List<string>(recent.Keys))if(recent[id]<now)recent.Remove(id);
            recent[nonce]=timestamp+10000;
            secret=code;
        }
        var parser=new System.Web.Script.Serialization.JavaScriptSerializer {RecursionLimit=8,MaxJsonLength=Limit};
        var command=parser.Deserialize<WallCommand>(json);
        if(command==null || command.session==null || !Regex.IsMatch(command.session,@"\A[0-9a-f]{32}\z"))return null;
        lock(sync) {
            if(code!=secret || closing)return null;
            if(command.op=="open") {
                if(now<nextOpen)return null;
                nextOpen=now+350;
                // Authorize the wallpaper, not a perpetual connection. Sessions
                // still begin with a fresh signed open and retain replay checks.
                if(!connected) {connected=true;expires=long.MaxValue;}
            } else if(!connected && command.op!="wake" && command.op!="sleep" && command.op!="device")return null;
        }
        command.pair=secret;
        string result=handle(command);
        if(result==null)return null;
        byte[] value=Utf8.GetBytes(result),mac=Sign(secret,"result."+message+"\n"+result);
        byte[] reply=new byte[mac.Length+value.Length];
        mac.CopyTo(reply,0);value.CopyTo(reply,mac.Length);
        return reply;
    }
    internal bool IsCurrent(string value) {lock(sync)return !closing && value==code && Now<expires;}
    private void Serve()
    {
        while (!closing)
        {
            try
            {
                using (var client = listener.AcceptTcpClient())
                {
                    long now = Now;
                    while (requests.Count > 0 && now - requests.Peek() > 1000) requests.Dequeue();
                    if (requests.Count >= 28) continue;
                    requests.Enqueue(now);
                    client.ReceiveTimeout = client.SendTimeout = 850;
                    using (var stream = client.GetStream()) Handle(stream);
                }
            }
            catch (SocketException) { if (!closing) Thread.Sleep(30); }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (System.Reflection.TargetInvocationException) { if(closing)return; }
            catch (FormatException) { }
            catch (OverflowException) { }
            catch (ObjectDisposedException) { if (closing) return; }
            catch (InvalidOperationException) { if (closing) return; }
        }
    }
    private static void Reply(Stream stream, string origin, string status, byte[] payload)
    {
        var header = "HTTP/1.1 " + status + "\r\nConnection: close\r\nCache-Control: no-store\r\n" +
            "Content-Type: application/octet-stream\r\nAccess-Control-Allow-Origin: " + origin + "\r\n" +
            "Access-Control-Allow-Methods: POST\r\nAccess-Control-Allow-Headers: content-type\r\n" +
            "Access-Control-Allow-Private-Network: true\r\nContent-Length: " + payload.Length + "\r\n\r\n";
        byte[] data = Encoding.ASCII.GetBytes(header);
        stream.Write(data, 0, data.Length);
        if (payload.Length > 0) stream.Write(payload, 0, payload.Length);
    }
    private void Handle(Stream stream)
    {
        // One size-limited HTTP/1.1 message per loopback connection. No URL
        // registration, server service, file serving, redirects or cookies.
        var clock = Stopwatch.StartNew();
        var buffer = new byte[8192];
        int size = 0, headEnd = -1;
        while (size < buffer.Length && clock.ElapsedMilliseconds < 1400)
        {
            int n = stream.Read(buffer, size, buffer.Length-size);
            if (n <= 0) return;
            for (int i = Math.Max(0, size-3); i < size+n-3; i++)
                if (buffer[i]==13 && buffer[i+1]==10 && buffer[i+2]==13 && buffer[i+3]==10) { headEnd=i; break; }
            size += n;
            if (headEnd >= 0) break;
        }
        if (headEnd < 0) return;
        var lines = Encoding.ASCII.GetString(buffer,0,headEnd).Split(new[]{"\r\n"}, StringSplitOptions.None);
        bool preflight = lines[0] == "OPTIONS /ct003/input HTTP/1.1";
        if (!preflight && lines[0] != "POST /ct003/input HTTP/1.1") return;
        var headers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        for (int i=1; i<lines.Length; i++)
        {
            int pos=lines[i].IndexOf(':');
            if (pos < 1) return;
            string name = lines[i].Substring(0,pos).Trim();
            if (headers.ContainsKey(name)) return;
            headers.Add(name,lines[i].Substring(pos+1).Trim());
        }
        string host, origin, length, contentType;
        if (!headers.TryGetValue("Host",out host) || host != "127.0.0.1:47383" ||
            !headers.TryGetValue("Origin",out origin) || (origin != "null" && origin != "file://") ||
            headers.ContainsKey("Transfer-Encoding")) return;
        if (preflight) { Reply(stream,origin,"204 No Content",new byte[0]); return; }
        int sizeBody;
        if (!headers.TryGetValue("Content-Length",out length) ||
            !int.TryParse(length,NumberStyles.None,CultureInfo.InvariantCulture,out sizeBody) ||
            sizeBody<116 || sizeBody>Limit || !headers.TryGetValue("Content-Type",out contentType) ||
            !contentType.Split(';')[0].Trim().Equals("text/plain",StringComparison.OrdinalIgnoreCase))return;
        int start=headEnd+4;
        if(size>start+sizeBody)return;
        if(start+sizeBody>buffer.Length)Array.Resize(ref buffer,start+sizeBody);
        while(size<start+sizeBody && clock.ElapsedMilliseconds<1600) {
            int n=stream.Read(buffer,size,start+sizeBody-size);
            if(n<=0)return;
            size+=n;
        }
        if(size!=start+sizeBody)return;
        var response=Process(Utf8.GetString(buffer,start,sizeBody));
        if(response==null) {Reply(stream,origin,"403 Forbidden",new byte[0]);return;}
        Reply(stream,origin,"200 OK",response);
    }
    public void Dispose()
    {
        lock (sync) { closing=true; code = null; recent.Clear(); }
        listener.Stop();
    }
}
