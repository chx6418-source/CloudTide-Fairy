using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

// The current user's Startup folder is also visible in Windows' startup apps.
// A shortcut with another target or arguments belongs to somebody else.
internal sealed class LoginShortcut
{
    private readonly string folder;
    private string FileName {get{return Path.Combine(folder,"CloudTide Fairy.lnk");}}
    internal static string Exe {get{return Path.Combine(SettingsStore.Root,"CloudTide.FairyInput.exe");}}
    internal LoginShortcut(string directory){folder=directory;}
    private static bool Shortcut(string path,bool create)
    {
        dynamic shell=null,link=null;
        try {
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            link=shell.CreateShortcut(path);
            if(create){
                link.TargetPath=Exe;
                link.WorkingDirectory=SettingsStore.Root;
                link.Arguments="--startup";
                link.Description="Fairy 壁纸服务扩展 · 登录时在托盘运行";
                link.Save();
            }
            return String.Equals((string)link.TargetPath,Exe,StringComparison.OrdinalIgnoreCase)
                && (string)link.Arguments=="--startup";
        }finally{
            if(link!=null)Marshal.FinalReleaseComObject((object)link);
            if(shell!=null)Marshal.FinalReleaseComObject((object)shell);
        }
    }
    internal bool Enabled {
        get{
            if(String.IsNullOrEmpty(folder)||!File.Exists(FileName))return false;
            try{return Shortcut(FileName,false);}
            catch(COMException){return false;}
        }
    }
    internal void Enable()
    {
        if(String.IsNullOrEmpty(folder))throw new UserError("找不到当前用户的 Windows 启动文件夹。");
        if(Enabled)return;
        if(File.Exists(FileName))throw new UserError("启动文件夹已有同名快捷方式，请先检查其目标。");
        Directory.CreateDirectory(folder);
        string temp=Path.Combine(Path.GetTempPath(),"CT003-"+Guid.NewGuid().ToString("N")+".lnk");
        try{
            Shortcut(temp,true);
            if(!Shortcut(temp,false))throw new UserError("无法核对 Fairy 启动快捷方式。");
            File.Move(temp,FileName);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal void Disable(){if(Enabled)File.Delete(FileName);}
}

internal static class DesktopStartup
{
    private const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name="CloudTide.FairyInput";
    private static LoginShortcut Login {get{return new LoginShortcut(Environment.GetFolderPath(Environment.SpecialFolder.Startup,Environment.SpecialFolderOption.DoNotVerify));}}
    internal static string Command {get{return "\""+LoginShortcut.Exe+"\" --startup";}}
    private static bool Legacy(RegistryKey key){
        return key!=null && String.Equals(key.GetValue(Name) as string,Command,StringComparison.OrdinalIgnoreCase);
    }
    internal static bool Enabled {
        get {if(Login.Enabled)return true;using(var key=Registry.CurrentUser.OpenSubKey(Run))return Legacy(key);}
    }
    internal static void SetLogin(bool enabled)
    {
        var login=Login;
        if(enabled) {
            // Keep an existing user registration, including its Windows on/off
            // setting. Do not install an extra launcher on ordinary upgrades.
            using(var key=Registry.CurrentUser.OpenSubKey(Run))if(Legacy(key))return;
            login.Enable();
        }else{
            login.Disable();
            using(var key=Registry.CurrentUser.OpenSubKey(Run)){
                if(!Legacy(key))return;
            }
            using(var key=Registry.CurrentUser.OpenSubKey(Run,true)){
                if(Legacy(key))key.DeleteValue(Name,false);
            }
        }
    }

    private static bool IsEngine(string path)
    {
        try{
            if(String.IsNullOrEmpty(path)||!Path.IsPathRooted(path)||path.StartsWith(@"\\")||!File.Exists(path))return false;
            var file=Path.GetFileName(path).ToLowerInvariant();
            var info=FileVersionInfo.GetVersionInfo(path);
            return (file=="wallpaper64.exe"||file=="wallpaper32.exe") &&
                info.ProductName=="Wallpaper Engine" && info.CompanyName=="Skutta Software GmbH";
        }catch(Exception){return false;}
    }

    internal static string FindEngine(string saved)
    {
        if(IsEngine(saved))return saved;
        foreach(var name in new[]{"wallpaper64","wallpaper32"})
            foreach(var process in Process.GetProcessesByName(name))using(process){
                try{string file=process.MainModule.FileName;if(IsEngine(file))return file;}catch(Exception){}
            }
        return "";
    }
    private static object PathValue(object value,params string[] keys)
    {
        foreach(string key in keys) {
            var map=value as Dictionary<string,object>;
            if(map==null||!map.TryGetValue(key,out value))return null;
        }
        return value;
    }
    internal static bool Selected(string root,string display)
    {
        var json=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
        var config=json.DeserializeObject(File.ReadAllText(Path.Combine(root,"config.json"),Encoding.UTF8));
        string selected=PathValue(config,Environment.UserName,"general","wallpaperconfig","selectedwallpapers",display,"file") as string;
        string project=Path.Combine(root,@"projects\myprojects\CT-003-Fairy-Workshop");
        if(String.IsNullOrEmpty(selected) || !String.Equals(selected.Replace('/','\\'),Path.Combine(project,"index.html"),StringComparison.OrdinalIgnoreCase))
            return false;
        var meta=json.DeserializeObject(File.ReadAllText(Path.Combine(project,"project.json"),Encoding.UTF8));
        return (string)PathValue(meta,"file")=="index.html" && PathValue(meta,"general","properties","ct003input")!=null
            && File.Exists(Path.Combine(project,"workshop-input.js"));
    }
    private static bool Running(string exe)
    {
        bool found=false;
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))using(p){
            try{if(String.Equals(p.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase))found=true;}catch(Exception){}
        }
        return found;
    }
    private static bool Start(string path,string args)
    {
        using(var process=Process.Start(new ProcessStartInfo(path,args){
            WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false,
            WindowStyle=ProcessWindowStyle.Hidden,CreateNoWindow=true
        })){
            return args=="" || (process.WaitForExit(4000) && process.ExitCode==0);
        }
    }

    // Restore the same pairing only to the local CT-003
    // project selected on the primary display. Never edit Wallpaper Engine's config.
    internal static bool Apply(string exe,string display,string code,bool login,bool single)
    {
        try {
            if(!IsEngine(exe)||!System.Text.RegularExpressions.Regex.IsMatch(code,"^[0-9a-f]{32}$"))return false;
            var folder=Path.GetDirectoryName(exe);
            if(!Selected(folder,display))return false;
            if(!Running(exe)){
                if(login)Start(exe,"");
                return false;
            }
            string target=single?"-monitor 0":"-location "+display;
            return Start(exe,"-control applyProperties "+target+" -properties RAW~({\"ct003input\":\""+code+"\"})~END");
        } catch(Exception) {return false;}
    }
}

// Wallpaper Engine drops runtime properties when its web renderer restarts.
// Observe only its own local processes. No secret is stored in the browser.
internal sealed class RendererWatch
{
    private string last;
    internal bool Changed(string key)
    {
        if(String.IsNullOrEmpty(key))return false;
        bool replaced=last!=null && key!=last;
        last=key;
        return replaced;
    }
    internal static string Current(string exe)
    {
        if(String.IsNullOrEmpty(exe))return "";
        var ids=new List<int>();
        string bin=Path.Combine(Path.GetDirectoryName(exe),"bin");
        foreach(var name in new[]{"webwallpaper64","webwallpaper32"}){
            string file=Path.Combine(bin,name+".exe");
            foreach(var p in Process.GetProcessesByName(name))using(p){
                try{if(String.Equals(p.MainModule.FileName,file,StringComparison.OrdinalIgnoreCase))ids.Add(p.Id);}
                catch(Exception){} // Process may have just exited.
            }
        }
        ids.Sort();
        return String.Join(",",ids);
    }
}

internal sealed partial class FairyInput
{
    private DateTime autoAt=DateTime.MaxValue;
    private readonly RendererWatch renderers=new RendererWatch();
    private DateTime inspectAt;
    private bool inspecting,waitingForRenderer;
    private bool pairingInProgress,launchEngine;
    private int autoTries;
    private void PlanLink(bool login)
    {
        if(!store.Installed || !settings.AutoPair || blocked || openedThisRun){autoAt=DateTime.MaxValue;return;}
        launchEngine=login;autoTries=0;
        autoAt=DateTime.UtcNow.AddSeconds(login?3:0.4);
    }
    private async void WatchRenderer()
    {
        if(inspecting || DateTime.UtcNow<inspectAt)return;
        inspectAt=DateTime.UtcNow.AddSeconds(4);
        inspecting=true;
        string exe=settings.WallpaperExe;
        try{
            string key=await Task.Run(()=>RendererWatch.Current(exe));
            if(IsDisposed || !settings.AutoPair || blocked || settings.WallpaperExe!=exe)return;
            if(key==""){waitingForRenderer=true;return;}
            bool changed=renderers.Changed(key) || waitingForRenderer;
            waitingForRenderer=false;
            if(!changed || pairingInProgress)return;
            openedThisRun=false;
            autoTries=0;launchEngine=false;
            autoAt=DateTime.UtcNow.AddMilliseconds(1100);
        }catch(Exception){ /* A later observation can recover after an engine restart. */ }
        finally{inspecting=false;}
    }
    private async void CheckLink()
    {
        if(!store.Installed || !settings.AutoPair || blocked)return;
        WatchRenderer();
        if(pairingInProgress || openedThisRun)return;
        if(DateTime.UtcNow<autoAt || dirty || Busy || endpoint.Expired)return;
        pairingInProgress=true;
        string exe=settings.WallpaperExe,code=pairing.Text;
        string display=Screen.PrimaryScreen.DeviceName.Replace('\\','/');
        bool single=Screen.AllScreens.Length==1,login=launchEngine;
        launchEngine=false;
        try{
            bool ok=await Task.Run(()=>DesktopStartup.Apply(exe,display,code,login,single));
            if(IsDisposed || !settings.AutoPair || pairing.Text!=code || openedThisRun || blocked)return;
            autoTries++;
            // A successful delivery ends startup work. Never rotate a stored pairing on a timer.
            autoAt=ok||autoTries>=16?DateTime.MaxValue:DateTime.UtcNow.AddSeconds(5);
            if(ok && !linked){
                endpoint.AwaitFirstUse(code);
                pairUntil=DateTime.MaxValue;
                if(page==0)SetStatus("已发送配对码，双击壁纸键盘连接");
            }else if(!ok && autoAt==DateTime.MaxValue && page==0)SetStatus("请在主屏打开工作间壁纸",true);
        }finally{pairingInProgress=false;}
    }
}
