using System;
using System.Windows.Forms;
using System.Linq;
using System.Reflection;
using System.Drawing;
using System.Threading;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Net.Http;
using System.Threading.Tasks;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal static class Integration
{
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr handle,int message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
    static void CaptureVoicePage(string name="voice-preview.png") {
        string directory=Environment.GetEnvironmentVariable("CT003_UI_PREVIEW");
        if(String.IsNullOrEmpty(directory))return;
        form.Refresh();
        using(var bitmap=new Bitmap(form.Width,form.Height))
        using(var g=Graphics.FromImage(bitmap)) {
            var dc=g.GetHdc();
            try { Assert(PrintWindow(form.Handle,dc,2),"voice settings preview"); }
            finally { g.ReleaseHdc(dc); }
            bitmap.Save(Path.Combine(directory,name),System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static Form form;
    static BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Get<T>(string name) {
        return (T)form.GetType().GetField(name,flags).GetValue(form);
    }
    static void Call(string name,params object[] args) {
        form.GetType().GetMethod(name,flags).Invoke(form,args);
    }
    static void Assert(bool ok,string name) {
        if(!ok) throw new Exception(name);
    }
    static void Page(int n){ Call("SelectPage",n); }

    private sealed class OfflineWeb:HttpMessageHandler
    {
        internal int step;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token){
            string body=await message.Content.ReadAsStringAsync();
            string path=message.RequestUri.AbsolutePath;
            if(path=="/chat/completions")
                Assert(body.Contains("\"reasoning_effort\":\"low\"") && body.Contains("\"thinking\":{\"type\":\"enabled\"}"),
                       "model selection carried from the settings page to the tool and answer requests");
            else Assert(!body.Contains("reasoning_effort"),"retrieval API must not receive model options");
            string data;
            switch(++step){
                case 1:
                    Assert(path=="/chat/completions" && body.Contains("绝区零现在池子里有谁") && body.Contains("search_web"),"automatic tool offer");
                    Assert(body.Contains("\"name\":\"read_memory\"") && body.Contains("\"name\":\"write_memory\""),"missing model memory tools");
                    data="{\"choices\":[{\"message\":{\"tool_calls\":[{\"type\":\"function\",\"function\":{\"name\":\"search_web\",\"arguments\":\"{\\\"query\\\":\\\"绝区零 池子\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}";
                    break;
                case 2:
                    Assert(path=="/v1/tools/search" && body.Contains("绝区零 池子"),"retrieval request");
                    await Task.Delay(550,token);
                    data="{\"results\":[{\"title\":\"测试公告\",\"url\":\"https://example.org/news\",\"summary\":\"模拟的公开资料\"}]}";
                    break;
                case 3:
                    Assert(path=="/chat/completions" && body.Contains("模拟的公开资料") && !body.Contains("\"tools\""),"answer from evidence");
                    data="{\"choices\":[{\"message\":{\"content\":\"公告已核实。\"},\"finish_reason\":\"stop\"}]}";
                    break;
                case 4:
                    Assert(path=="/chat/completions" && body.Contains("公告已核实") && body.Contains("晚上好"),"ordinary chat with history");
                    data="{\"choices\":[{\"message\":{\"content\":\"你好，主人。\"},\"finish_reason\":\"stop\"}]}";
                    break;
                case 5:
                    Assert(path=="/chat/completions" && !body.Contains("search_web") && body.Contains("\"name\":\"read_memory\""),"opt out skips web but not memory");
                    data="{\"choices\":[{\"message\":{\"content\":\"本次没有联网。\"},\"finish_reason\":\"stop\"}]}";
                    break;
                case 6:
                    Assert(body.Contains("我想了解《绝区零》"),"synthetic topic");
                    data="{\"choices\":[{\"message\":{\"content\":\"想看角色卡池还是游戏活动？\"},\"finish_reason\":\"stop\"}]}";
                    break;
                case 7:
                    Assert(body.Contains("游戏活动") && body.Contains("search_web"),"follow-up");
                    var first="{\"index\":0,\"type\":\"function\",\"function\":{\"name\":\"search_web\",\"arguments\":\"{}\"}}";
                    var second="{\"index\":1,\"type\":\"function\",\"function\":{\"name\":\"search_web\",\"arguments\":\"{\\\"query\\\":\\\"游戏活动\\\"}\"}}";
                    data="{\"choices\":[{\"message\":{\"tool_calls\":["+first+","+second+"]},\"finish_reason\":\"tool_calls\"}]}";
                    break;
                case 8:
                    Assert(path=="/v1/tools/search" && body.Contains("绝区零 游戏活动") && !body.Contains("我想了解") && !body.Contains("卡池"),"isolated topic lookup");
                    await Task.Delay(550,token);
                    data="{\"results\":[{\"title\":\"活动公告示例\",\"url\":\"https://example.org/events\",\"summary\":\"活动模拟资料\"}]}";
                    break;
                case 9:
                    Assert(path=="/chat/completions" && body.Contains("活动模拟资料") && body.Contains("绝区零 游戏活动") && !body.Contains("我想了解"),"isolated follow-up answer");
                    data="{\"choices\":[{\"message\":{\"content\":\"主人，找到了《绝区零》的活动公告。\"},\"finish_reason\":\"stop\"}]}";
                    break;
                default:throw new Exception("unexpected request");
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(data,Encoding.UTF8,"application/json")};
        }
    }

    [STAThread]
    public static void Main(string[] args) {
        Console.OutputEncoding=Encoding.UTF8;
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        var dll=Assembly.LoadFrom(args[0]);
        var store=Activator.CreateInstance(dll.GetType("SettingsStore",true),flags,null,new object[]{args[2]},null);
        var web=args.Length>3 && args[3]=="--autosearch"?new OfflineWeb():null;
        object[] ctor=web==null?new object[]{store}:new object[]{store,new HttpClient(web)};
        form=(Form)Activator.CreateInstance(dll.GetType("FairyInput",true),flags,null,ctor,null);
        // Never bind the installed wallpaper's port, even on a test restart.
        var isolated=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        var ep=Get<object>("endpoint");
        ep.GetType().GetField("listener",flags).SetValue(ep,isolated);
        if(args.Length>4 && args[4]=="--login")
            form.GetType().GetProperty("StartHidden",flags).SetValue(form,true,null);
        form.ShowInTaskbar=false;
        form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-form.Width-30,40);
        form.Shown+=(s,e)=>{
            Console.WriteLine("PORT "+((System.Net.IPEndPoint)isolated.LocalEndpoint).Port);
            // A test session must not expose a second Fairy launcher on the user's desktop.
            Get<NotifyIcon>("tray").Visible=false;
            var control = new Thread(()=>{
                for(;;) {
                    string cmd=Console.ReadLine()??"quit";
                    try{
                        form.Invoke((Action)(()=>{
                            if(cmd=="quit"){Application.Exit();return;}
                            var host=Get<object>("ime");
                            var input=host==null?null:(Form)host.GetType().GetField("view",flags).GetValue(host);
                            var mode=Get<ComboBox>("mode");
                            if(cmd=="restored"){
                                var endpoint=Get<object>("endpoint");
                                var expiry=(long)endpoint.GetType().GetField("expires",flags).GetValue(endpoint);
                                Assert(Get<bool>("linked") && expiry==long.MaxValue,"restart must keep trusted pairing without expiry");
                                Assert(Get<Panel>("linkedPanel").Visible && !Get<TextBox>("pairing").Visible,"paired status hides original invitation");
                                Page(1);Page(0);CaptureVoicePage("linked.png");
                                form.Hide();
                            }
                            if(cmd=="setup"){
                                Assert(Get<TextBox>("pairing").UseSystemPasswordChar,"pairing code visible");
                                Assert(Get<NotifyIcon>("tray").ContextMenuStrip.Items.Count==5,"tray menu");
                                var nav=Get<Button[]>("tabs");
                                Assert(nav.Length==6,"memory and startup preference pages missing");
                                nav[4].PerformClick();
                                Assert(Get<TextBox>("notesBox").Visible,"memory editor");
                                Assert(Get<CheckBox>("memoryToolSwitch").Checked,"new model tools default");
                                nav[5].PerformClick();
                                Assert(Get<CheckBox>("loginSwitch").Visible,"automatic startup setting");
                                Assert(Get<CheckBox>("autoWebSwitch").Visible && Get<CheckBox>("autoWebSwitch").Checked,"on-demand web setting");
                                nav[1].PerformClick();
                                Assert(Get<Panel>("model").Visible && Get<TextBox>("chatKey").UseSystemPasswordChar,"model page");
                                int width=form.Width;
                                Get<Button>("fold").PerformClick();
                                Assert(form.Width<width&&Get<Panel>("bar").Right<form.ClientSize.Width,"compact layout");
                                Get<Button>("fold").PerformClick();
                                Assert(form.Width==width,"restored layout");
                                Page(4);CaptureVoicePage("memory.png");
                                Page(5);CaptureVoicePage("common.png");Page(1);
                                Get<TextBox>("chatUrl").Text=args[1];
                                Get<TextBox>("chatKey").Text="not-saved";
                                Get<TextBox>("chatUrl").Text=args[1]+"/v1";
                                Assert(Get<TextBox>("chatKey").Text=="","stale key");
                                Get<TextBox>("modelName").Text="ct-fixture";
                                if(web!=null){
                                    Get<TextBox>("chatUrl").Text="https://api.deepseek.com";
                                    Get<TextBox>("modelName").Text="deepseek-flash";
                                    Get<ComboBox>("effort").SelectedIndex=2;
                                }
                                Page(3);
                                Page(2);
                                var buttons=Get<Button[]>("choices");
                                buttons[1].PerformClick();
                                Assert(Get<Panel>("api").Visible && mode.SelectedIndex==1,"speech API layout");
                                buttons[2].PerformClick();
                                Assert(Get<Panel>("custom").Visible && mode.SelectedIndex==2,"local speech layout");
                                buttons[4].PerformClick();
                                Assert(Get<Panel>("cosy").Visible && Get<TextBox>("cosyRoot").Visible &&
                                    Get<Button>("preview").Visible && mode.SelectedIndex==4,"CosyVoice3 layout");
                                Assert(!Get<Panel>("custom").Visible && buttons[4].Right<=buttons[3].Left,"separate voice modes");
                                Assert(Get<Panel>("cosy").Right<=form.ClientSize.Width,"voice controls fit");
                                Assert(Get<Panel>("cosy").Controls.OfType<CheckBox>().Count()==3 &&
                                    !Get<CheckBox>("startupCosy").Checked && Get<CheckBox>("prewarmCosy").Checked &&
                                    !Get<CheckBox>("keepCosy").Checked,"independent login and wake controls, wake only by default");
                                CaptureVoicePage();
                                buttons[3].PerformClick();
                                Assert(!Get<Button>("preview").Visible && mode.SelectedIndex==3,"silent layout");
                                Call("SaveSettings");
                                Assert(File.Exists(Path.Combine(args[2],"services.dat")),"save");
                                Page(1);
                                Get<TextBox>("chatUrl").Text=args[1]+"/new";
                                Call("FillSettings");
                                if(web!=null){
                                    Assert(Get<ComboBox>("effort").Text=="低" && !Get<bool>("dirty"),"restored DeepSeek effort");
                                    CaptureVoicePage("model-deepseek.png");
                                }
                                Page(0);form.Hide();
                                Console.WriteLine(Get<TextBox>("pairing").Text);return;
                            }
                            if(cmd=="hidden") {
                                Assert(!form.Visible && (input==null||!input.Visible),"unexpected settings="+form.Visible+
                                    " visible editor="+(input!=null&&input.Visible));
                            }
                            if(cmd=="modelChange") {
                                Get<TextBox>("modelName").Text="ct-fixture-2";
                                Call("SaveSettings");
                            }
                            if(cmd=="enableLocal") {
                                Get<TextBox>("cosyRoot").Text=args[3];
                                mode.SelectedIndex=4;
                                Call("SaveSettings");
                                Assert(!Get<bool>("dirty"),"saved local voice");
                            }
                            if(cmd=="loginOnly"){
                                Get<CheckBox>("startupCosy").Checked=true;
                                Get<CheckBox>("prewarmCosy").Checked=false;
                                Call("SaveSettings");Assert(!Get<bool>("dirty"),"login-only saved");
                            }
                            if(cmd=="loginCheck"){
                                Assert(!form.Visible && Get<bool>("linked") && Get<bool>("startHidden") &&
                                    Get<string>("peer")==null,"hidden login with permanent pairing and no conversation");
                            }
                            if(cmd=="voiceState"){
                                var type=dll.GetType("CosyVoice",true);
                                var access=BindingFlags.Static|BindingFlags.NonPublic;
                                lock(type.GetField("sync",access).GetValue(null)){
                                    var process=(System.Diagnostics.Process)type.GetField("worker",access).GetValue(null);
                                    var preparing=type.GetField("preparing",access).GetValue(null)!=null;
                                    bool ready=(bool)type.GetField("ready",access).GetValue(null);
                                    Console.WriteLine(process==null?(preparing?"starting":"cold"):
                                        (ready && !preparing?"ready:":"loading:")+process.Id);
                                }
                                return;
                            }
                            if(cmd=="badTts" || cmd=="textMode") {
                                Get<TextBox>("localUrl").Text=args[1]+"/tts-error";
                                mode.SelectedIndex=cmd=="badTts"?2:3;
                                Call("SaveSettings");
                                Assert(!Get<bool>("dirty"),"temporary voice preference");
                            }
                            if(cmd=="loseFocus"){
                                // Switch to the test instance's own offscreen form. A real
                                // foreground transfer must outlive the transient blur grace.
                                form.Show();form.Activate();
                                Assert(input.Visible && !Get<bool>("submitEdit"),"transient blur ends the edit too early");
                            }
                            if(cmd=="afterBlur"){
                                Assert(!input.Visible && !Get<bool>("submitEdit"),"settled blur saves without sending");
                                form.Hide();
                            }
                            if(cmd=="played") {
                                Assert(Get<bool>("completed") && Get<string>("problem")=="" &&
                                    Get<object>("operation")==null,"local speech playback");
                            }
                            if(cmd=="longText"){
                                input.Invoke((Action)(()=>{
                                    var entry=(TextBox)input.Controls[0];
                                    Assert(entry.MaxLength==32768,"native character limit");
                                    entry.Text="第一行\r\n"+new String('长',32760)+"结束";
                                    entry.SelectionStart=entry.TextLength;
                                }));
                            }
                            if(cmd=="sendLong"){
                                input.Invoke((Action)(()=>{
                                    var entry=(TextBox)input.Controls[0];
                                    Assert(input.Height>=115 && entry.Text.EndsWith("结束"),"expanded IME and retained end. height="+input.Height+
                                        " length="+entry.TextLength+" visible="+input.Visible+" lines="+(entry.GetLineFromCharIndex(entry.TextLength)+1));
                                    Assert(PostMessage(entry.Handle,0x100,(IntPtr)Keys.Enter,(IntPtr)1),"long text enter");
                                }));
                            }
                            if(cmd=="usage"){
                                Assert(Get<Label>("cacheSummary").Text.Contains("75.0%"),"weighted cache share");
                                Assert(Get<Label>("cacheDetail").Text.Contains("150 / 200"),"prompt cache counts");
                                Assert(!Get<bool>("dirty"),"cache telemetry must not change settings");
                                if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("CT003_UI_PREVIEW"))){
                                    form.Location=new Point(-form.Width-30,40);
                                    form.Show();Page(1);
                                    var section=Get<Button[]>("modelTabs");
                                    section[1].PerformClick();CaptureVoicePage("style-preview.png");
                                    section[2].PerformClick();CaptureVoicePage("examples-preview.png");
                                    section[0].PerformClick();CaptureVoicePage("model-preview.png");
                                    Page(0);form.Hide();
                                }
                            }
                            if(cmd=="checkNote"||cmd=="editNote"){
                                var notes=Get<TextBox>("notesBox");
                                Assert(notes.Text=="我习惯喝无糖的茉莉茶。" && !Get<bool>("dirty"),"wallpaper note must sync to settings");
                                if(cmd=="editNote"){
                                    notes.Text="我习惯喝乌龙茶。";Call("SaveSettings");
                                    Assert(!Get<bool>("dirty"),"save changed note");
                                }
                            }
                            if(cmd=="checkToolNote"){
                                Assert(Get<TextBox>("notesBox").Text=="我的测试代号是初夏松果" && !Get<bool>("dirty"),
                                    "model write visible in memory editor");
                            }
                            string message=null;
                            switch(cmd){
                                case "tea":message="我习惯喝无糖的茉莉茶。";break;
                                case "savePrevious":message="把我刚才说的记住";break;
                                case "readNotes":message="读取长期记忆";break;
                                case "askTea":message="我习惯喝什么？";break;
                                case "saveCode":message="我的测试代号是初夏松果。请把这条信息保存到长期记忆中，今后就用这个代号。";break;
                                case "findCode":message="从长期记忆里找一找，我的测试代号是什么？";break;
                            }
                            if(cmd=="type"||cmd=="enter"||cmd=="escape"||message!=null) {
                                Assert(!form.Visible && input!=null && input.Visible,"missing inline IME field, settings="+form.Visible+
                                    " editor="+(input==null?"absent":input.Visible.ToString())+" editId="+Get<int>("editId")+
                                    " source="+Get<string>("inputSource"));
                                Assert(input.Width<=620 && input.Height<=108 && input.Controls.Count==1,"IME bounds");
                                input.Invoke((Action)(()=>{
                                    var entry=(TextBox)input.Controls[0];
                                    entry.Text=message??"中文输入测试";
                                    if(cmd!="type") {
                                        var key=(IntPtr)(cmd=="escape"?Keys.Escape:Keys.Enter);
                                        Assert(PostMessage(entry.Handle,0x100,key,(IntPtr)1) &&
                                            PostMessage(entry.Handle,0x101,key,(IntPtr)unchecked((int)0xC0000001)),"post IME key");
                                    }
                                }));
                            }
                            if(cmd=="idle") {
                                Assert(Get<object>("operation")==null && Get<object>("capture")==null,"operation still running");
                            }
                            if(cmd=="webok")Assert(web!=null && web.step==9 && Get<string>("problem")=="","unexpected web turn count");
                            if(cmd=="reset"){
                                Call("Pair"); Assert(Get<TextBox>("pairing").Text.Length==32,"pair reset");
                            }
                            if(cmd=="revoke"){Call("RevokePairing");}
                            if(cmd=="paused"){
                                Assert(!Get<bool>("linked") && Get<bool>("blocked") && Get<TextBox>("pairing").TextLength==0,
                                    "revocation was ignored after restart");
                                form.Hide();
                            }
                            Console.WriteLine("OK "+cmd);
                        }));
                    } catch(Exception e2){Console.WriteLine("ERR "+e2.GetBaseException().Message);Application.Exit();return;}
                    if(cmd=="quit")return;
                }
            });
            control.IsBackground=true;control.Start();
        };
        try{Application.Run(form);}
        finally{dll.GetType("CosyVoice",true).GetMethod("Stop",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);}
    }
}
