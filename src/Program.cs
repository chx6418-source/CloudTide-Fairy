using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Fairy 壁纸服务扩展")]
[assembly: AssemblyProduct("CloudTide CT-003")]
[assembly: AssemblyVersion("0.6.0.0")]
[assembly: AssemblyInformationalVersion("0.6.0")]
// Plain csc builds have no SDK-generated framework attribute. Without it the
// legacy runtime rejects SystemDefault before the HTTPS handshake begins.
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

internal static class Program
{
    private const string Title = "Fairy 壁纸服务扩展";
    internal static EventWaitHandle AcquireInstance(string name,bool startup)
    {
        // A retiring process can still own its activation event after it
        // stopped listening. Do not keep that event alive between attempts.
        for(int attempt=0;;attempt++){
            bool created;
            var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name,out created);
            if(created)return signal;
            using(signal){if(!startup)signal.Set();}
            if(!startup || attempt==6)return null;
            Thread.Sleep(Math.Min(400,50<<attempt));
        }
    }
    [STAThread]
    private static void Main(string[] args)
    {
        System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.SystemDefault;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var root = SettingsStore.Root;
        try {
            string installed = Path.Combine(root, "CloudTide.FairyInput.exe");
            if (String.Equals(installed, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) {
                bool startup=args.Length==1 && args[0]=="--startup";
                using(var activate=AcquireInstance(@"Local\CloudTide.CT003.Fairy.Settings",startup)){
                    if(activate==null)return;
                    var form=new FairyInput();
                    form.StartHidden=startup;
                    // An early second launch leaves the event signalled until the
                    // UI handle is ready to process the request.
                    System.Threading.RegisteredWaitHandle registration=null;
                    form.Shown+=(sender,e)=>{
                        registration=System.Threading.ThreadPool.RegisterWaitForSingleObject(activate,
                            (state,expired)=>form.Reveal(),null,-1,false);
                    };
                    try { Application.Run(form); }
                    finally { if(registration!=null)registration.Unregister(null);CosyVoice.Stop(); }
                }
                return;
            }
            if (!File.Exists(installed)) {
                var choice = MessageBox.Show("将 Fairy 壁纸服务扩展安装到当前用户目录并打开？\n\n" + root +
                    "\n\n对话在工作间壁纸内进行。可在「常规」里选择是否登录时启动。", Title,
                    MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2);
                if (choice != DialogResult.OK) return;
                Directory.CreateDirectory(root);
                File.Copy(Application.ExecutablePath, installed, false);
            }
            using (var hash = SHA256.Create()) {
                var current = hash.ComputeHash(File.ReadAllBytes(Application.ExecutablePath));
                var existing = hash.ComputeHash(File.ReadAllBytes(installed));
                if (!String.Equals(Convert.ToBase64String(current),Convert.ToBase64String(existing))) {
                    if (MessageBox.Show("发现已安装版本。请先从托盘退出旧版。\n\n是否更新程序并保留设置？\n" + root,
                        Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                    var upgrade = installed + "." + Guid.NewGuid().ToString("N") + ".new";
                    File.Copy(Application.ExecutablePath,upgrade,false);
                    try { File.Replace(upgrade,installed,null); }
                    finally { if (File.Exists(upgrade)) File.Delete(upgrade); }
                }
            }
            Process.Start(new ProcessStartInfo(installed) { UseShellExecute = false, WorkingDirectory = root });
        }
        catch (UnauthorizedAccessException) { MessageBox.Show("当前用户无法访问扩展目录。\n" + root,Title); }
        catch (IOException) { MessageBox.Show("无法打开扩展文件，请检查目录。\n" + root,Title); }
        catch (System.ComponentModel.Win32Exception) { MessageBox.Show("Windows 未能打开扩展。",Title); }
    }
}
