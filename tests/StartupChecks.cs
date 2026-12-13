using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static partial class WindowChecks
{
    static void PumpUntil(Func<bool> stop,int timeout)
    {
        var clock=Stopwatch.StartNew();
        do{Application.DoEvents();Thread.Sleep(15);}
        while(!stop() && clock.ElapsedMilliseconds<timeout);
    }
    static bool Probe(int port)
    {
        using(var tcp=new TcpClient()){
            tcp.Connect(IPAddress.Loopback,port);
            tcp.ReceiveTimeout=2000;
            byte[] req=Encoding.ASCII.GetBytes("OPTIONS /ct003/input HTTP/1.1\r\nHost: 127.0.0.1:47383\r\nOrigin: null\r\n\r\n");
            var stream=tcp.GetStream();
            stream.Write(req,0,req.Length);
            using(var reader=new System.IO.StreamReader(stream))return reader.ReadLine()=="HTTP/1.1 204 No Content";
        }
    }
    static void CheckOwnership(Assembly assembly)
    {
        var acquire=assembly.GetType("Program").GetMethod("AcquireInstance",BindingFlags.NonPublic|BindingFlags.Static);
        string name=@"Local\CT003.test."+Guid.NewGuid().ToString("N");
        Func<bool,EventWaitHandle> open=login=>(EventWaitHandle)acquire.Invoke(null,new object[]{name,login});
        using(var current=open(true)){
            using(var other=open(true))Check(other==null && !current.WaitOne(0),"login duplicate leaves the original hidden");
            using(var other=open(false))Check(other==null && current.WaitOne(0),"manual second launch requests settings");
            var release=new Thread(()=>{Thread.Sleep(280);current.Dispose();});
            release.Start();
            using(var next=open(true))Check(next!=null,"login takes over after the old process finishes closing");
            release.Join();
        }
    }
    static int CheckStartup(Assembly assembly,object endpoint)
    {
        var busy=new TcpListener(IPAddress.Loopback,0){ExclusiveAddressUse=true};
        busy.Start();
        try{
            var port=((IPEndPoint)busy.LocalEndpoint).Port;
            var test=new TcpListener(IPAddress.Loopback,port);
            endpoint.GetType().GetField("listener",Private).SetValue(endpoint,test);
            var start=endpoint.GetType().GetMethod("Start",Private);
            // Check before showing the form. Older builds would block on a modal alert.
            Check(Object.Equals(false,start.Invoke(endpoint,null)) && !test.Server.IsBound,
                "an exclusive listener defers startup without taking over the port");
            string pair=Field<TextBox>("pairing").Text;
            window.Show();
            PumpUntil(()=>false,5300);
            Check(!window.Visible && !window.IsDisposed && icon.Visible && icon.Text.Contains("重试")
                && Field<System.Windows.Forms.Timer>("timer").Enabled && !test.Server.IsBound,
                "hidden first launch remains in the tray for a sustained conflict");
            busy.Stop();
            PumpUntil(()=>test.Server.IsBound,9000);
            Check(test.Server.IsBound && test.ExclusiveAddressUse && Probe(port),
                "the original instance responds after the port is released");
            Check(!window.Visible && icon.Visible && icon.Text==window.Text && Field<TextBox>("pairing").Text==pair,
                "recovery keeps the original pairing and does not show settings");
            Check(Object.Equals(true,start.Invoke(endpoint,null)) && Probe(port),"listener start is idempotent");
            window.Dispose();
            Check(Object.Equals(false,start.Invoke(endpoint,null)) && !icon.Visible,
                "disposed service cannot be restarted by a pending tick");
            CheckOwnership(assembly);
        }catch(Exception e){
            var cause=e.GetBaseException();
            Console.Error.WriteLine("FAIL startup: "+cause.GetType().Name+" "+cause.Message);failures++;
        }finally{busy.Stop();window.Dispose();}
        return failures>0?1:0;
    }
}
