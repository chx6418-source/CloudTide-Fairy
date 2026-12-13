using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed partial class FairyInput
{
    private sealed class PairRecord
    {
        public string Key { get;set; }
        public bool Paused { get;set; }
    }
    private readonly Panel linkedPanel=new Panel();
    private Label pairedInfo,pairedTitle;
    private bool remembered,blocked,openedThisRun;
    private string PairFile {get{return Path.Combine(store.Folder,"pairing.dat");}}
    private string LinkStatus {get{return remembered?"已永久配对":"配对未能保存";}}

    private void LoadPairing()
    {
        try{
            if(!File.Exists(PairFile)){Pair();return;}
            var saved=SettingsStore.ReadProtected<PairRecord>(PairFile);
            if(saved.Paused){PausePairing("已解除配对");return;}
            if(String.IsNullOrEmpty(saved.Key))throw new InvalidDataException();
            endpoint.RestorePairing(saved.Key);
            pairing.Text=saved.Key;
            linked=remembered=true;
            ShowLinkState();
        }catch(Exception){
            // Preserve unreadable data until the owner explicitly chooses a new pairing.
            PausePairing("原配对不可用，请重新配对");
        }
    }
    private void ConfirmPairing(string current)
    {
        openedThisRun=true;
        autoAt=DateTime.MaxValue;
        if(!remembered){
            try{
                SettingsStore.WriteProtected(PairFile,new PairRecord{Key=current});
                remembered=true;
            }catch(Exception){remembered=false;}
        }
        linked=true;
        ShowLinkState();
        if(page==0)SetStatus(LinkStatus,!remembered);
    }
    private void ShowLinkState()
    {
        pairing.Parent.Visible=copy.Visible=!linked;
        linkedPanel.Visible=linked;
        if(!linked)return;
        linkedPanel.BringToFront();
        lifetime.Text=LinkStatus;
        pairedTitle.Text=LinkStatus;
        pairedTitle.ForeColor=remembered?mint:warning;
        pairedInfo.Text=remembered?"这台电脑会记住工作间。重启扩展或电脑后仍然有效。":
            "本次可以使用。请检查本机目录权限，再次连接时会重试保存。";
    }
    private void BeginPairing()
    {
        if(linked && MessageBox.Show(this,"重新配对会立即撤销当前配对。确定更换吗？","更换壁纸配对",
            MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        try{Pair();PlanLink(false);}
        catch(Exception){SetStatus("无法更新配对记录，请检查目录权限",true);}
    }
    private void PausePairing(string message)
    {
        ResetWeb();
        endpoint.RestorePairing(null);
        autoAt=DateTime.MaxValue;
        blocked=true;remembered=linked=openedThisRun=false;
        pairing.Clear();copy.Enabled=false;copy.Text="复制配对码";copy.Symbol=Mark.Copy;
        lifetime.Text=message;lifetime.ForeColor=warning;
        ShowLinkState();
        if(page==0)SetStatus("已暂停配对",true);
    }
    private void RevokePairing()
    {
        // Persist the pause so that automatic startup cannot silently undo a revocation.
        SettingsStore.WriteProtected(PairFile,new PairRecord{Paused=true});
        PausePairing("已解除，点右侧重新配对");
    }
    private void BuildLinkedPanel()
    {
        linkedPanel.SetBounds(0,152,528,238);linkedPanel.BackColor=dark;
        setup.Controls.Add(linkedPanel);
        var card=new Card{BackColor=soft,FillColor=soft,Stroke=Color.Transparent};
        card.SetBounds(0,7,528,88);linkedPanel.Controls.Add(card);
        card.Paint+=(s,e)=>Glyph(e.Graphics,Mark.Check,mint,31,31,23);
        pairedTitle=LabelAt(card,"",53,14,440,27,11.5f,mint,true);
        pairedInfo=LabelAt(card,"",53,45,468,26,9.4f,muted);
        LabelAt(linkedPanel,"双击壁纸里的键盘即可对话。日常使用无需再次配对。",0,106,528,26,10,ink);
        LabelAt(linkedPanel,"配对记录由当前 Windows 用户加密保存。解除后会暂停自动配对。",0,136,528,25,9.4f,muted);
        ActionAt(linkedPanel,"重新配对",Mark.Refresh,Style.Outline,0,181,138,41).Click+=(s,e)=>BeginPairing();
        ActionAt(linkedPanel,"解除配对",Mark.Close,Style.Danger,382,181,146,41).Click+=(s,e)=>{
            if(MessageBox.Show(this,"确定解除工作间配对并暂停自动配对？对话记忆与模型设置都会保留。",
                "解除壁纸配对",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            try{RevokePairing();}catch(Exception){SetStatus("解除配对失败，请检查目录权限",true);}
        };
    }
}
