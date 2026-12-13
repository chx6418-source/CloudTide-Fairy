using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Net;
using System.Net.Sockets;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal static partial class WindowChecks
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static Form window;
    static NotifyIcon icon;
    static int failures;
    static T Field<T>(string name){return (T)window.GetType().GetField(name,Private).GetValue(window);}
    static void Call(string name){window.GetType().GetMethod(name,Private).Invoke(window,null);}
    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int l,t,r,b; }
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr handle,out Bounds bounds);
    static void Check(bool ok,string name)
    {
        if(!ok)failures++;
        Console.WriteLine((ok?"PASS ":"FAIL ")+name);
    }
    static async Task VerifyWindow(string route,int page,int width=738)
    {
        await Task.Delay(140);
        Bounds b;
        if(!GetWindowRect(window.Handle,out b))throw new Exception("No actual window rectangle");
        var r=Rectangle.FromLTRB(b.l,b.t,b.r,b.b);
        var work=Screen.FromRectangle(r).WorkingArea;
        bool normal=window.Visible && window.ShowInTaskbar && window.WindowState==FormWindowState.Normal &&
            IsWindowVisible(window.Handle) && !IsIconic(window.Handle) && window.Opacity==1;
        Check(normal && r.Width==width && r.Height==548 && work.Contains(r) && Field<int>("page")==page &&
            Field<Panel[]>("pages")[page].Visible,route+" native="+r+" work="+work+" state="+window.WindowState);
    }
    static void DoubleClick()
    {
        typeof(NotifyIcon).GetMethod("OnDoubleClick",Private).Invoke(icon,
            new object[]{new MouseEventArgs(MouseButtons.Left,2,0,0,0)});
    }
    static void CheckDialogueEditor()
    {
        var effort=window.Controls.Find("reasoningEffort",true);
        Check(effort.Length==1 && effort[0].Visible,"model page exposes thinking effort");
        if(effort.Length==1){
            var select=(ComboBox)effort[0];
            var url=Field<TextBox>("chatUrl");
            url.Text="https://api.deepseek.com/v1";
            Check(select.SelectedIndex==0 && select.Items.Count==5,"official effort offers auto, off, low, high and max");
            select.SelectedIndex=3;
            var data1=window.GetType().GetMethod("ReadSettings",Private).Invoke(window,null);
            Check(Field<bool>("dirty") && (string)data1.GetType().GetField("ReasoningEffort").GetValue(data1)=="high",
                "saving selection uses high on official API");
            url.Text="https://example.org/v1";
            Check(select.Items.Count==8 && select.SelectedIndex==0,"switching providers resets incompatible effort");
            select.SelectedIndex=4;
            url.Text="https://api.deepseek.com";
            Check(select.Items.Count==5 && select.SelectedIndex==0,"no stale medium value on DeepSeek");
            Call("FillSettings");
            Check(select.SelectedIndex==0 && !Field<bool>("dirty"),"undo restores saved effort");
        }
        var choices=window.GetType().GetField("modelTabs",Private);
        Check(choices!=null,"model settings offer separate style and dialogue editors");
        if(choices==null)return;
        var buttons=(Button[])choices.GetValue(window);
        var style=Field<TextBox>("persona");
        var examples=Field<TextBox>("dialogueExamples");
        var role=style.Text;
        buttons[1].PerformClick();
        Check(style.Visible && !examples.Visible && style.Multiline && style.Height>=180 && !Field<bool>("dirty"),
            "style editor has room for paragraphs, opening it makes no changes");
        style.Text="自定义语气";
        buttons[2].PerformClick();
        Check(!style.Visible && examples.Visible && examples.Text.Contains("Fairy") &&
            examples.ScrollBars==ScrollBars.Vertical && Field<bool>("dirty"),"examples scroll independently of the persona");
        examples.Clear();
        object data=window.GetType().GetMethod("ReadSettings",Private).Invoke(window,null);
        Check((string)data.GetType().GetField("DialogueExamples").GetValue(data)=="" &&
            (string)data.GetType().GetField("Persona").GetValue(data)=="自定义语气","form preserves deliberate opt-out");
        Call("FillSettings");
        buttons[0].PerformClick();
        Check(Field<TextBox>("chatUrl").Visible && style.Text==role && examples.Text.Length>0 && !Field<bool>("dirty"),
            "undo restores both fields and API settings remain accessible");
    }
    static async void Run()
    {
        try{
            await Task.Delay(120);
            Check(!window.Visible && icon.Visible,"startup in tray");
            // Do not leave a second icon on the user's desktop during the checks.
            icon.Visible=false;
            DoubleClick();
            await VerifyWindow("first tray double-click",0);
            window.Hide();
            icon.ContextMenuStrip.Items[0].PerformClick();
            await VerifyWindow("model menu",1);
            CheckDialogueEditor();
            window.Hide();
            await Task.Run(()=>Call("Reveal"));
            await VerifyWindow("second launch",0);
            window.Bounds=new Rectangle(-32000,-32000,3,3);
            DoubleClick();
            await VerifyWindow("visible but offscreen",0);
            window.WindowState=FormWindowState.Minimized;
            window.Hide();
            DoubleClick();
            await VerifyWindow("restore from minimized",0);
            Call("Fold");
            window.Hide();
            icon.ContextMenuStrip.Items[0].PerformClick();
            await VerifyWindow("collapsed sidebar",1,646);
            Call("Fold");
            for(int n=0;n<3;n++){
                window.Hide();
                await Task.Run(()=>Call("Reveal"));
                await VerifyWindow("reopen "+(n+1),0);
            }
        }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());failures++;}
        finally{Application.Exit();}
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        var assembly=Assembly.LoadFrom(args[0]);
        var store=Activator.CreateInstance(assembly.GetType("SettingsStore",true),Private,null,new object[]{args[1]},null);
        window=(Form)Activator.CreateInstance(assembly.GetType("FairyInput",true),Private,null,new object[]{store},null);
        window.GetType().GetProperty("StartHidden",Private).SetValue(window,true,null);
        // This test exercises the shipped binary without taking the installed extension's port.
        var endpoint=Field<object>("endpoint");
        endpoint.GetType().GetField("listener",Private).SetValue(endpoint,new TcpListener(IPAddress.Loopback,0));
        icon=Field<NotifyIcon>("tray");
        if(args.Length>2 && args[2]=="--startup")return CheckStartup(assembly,endpoint);
        if(args.Length>2){
            CheckLayout(assembly,args[2]=="--layout"?null:args[2]);
            window.Dispose();
            return failures>0?1:0;
        }
        window.Shown+=(s,e)=>window.BeginInvoke((Action)Run);
        Application.Run(window);
        return failures>0?1:0;
    }
}
