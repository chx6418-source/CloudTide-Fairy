using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class FairyInput
{
    private readonly Panel memoryPage=new Panel(),commonPage=new Panel();
    private readonly TextBox notesBox=new TextBox();
    private readonly CheckBox memoryToolSwitch=new Switch();
    private readonly CheckBox loginSwitch=new Switch(),pairingSwitch=new Switch(),autoWebSwitch=new Switch();
    private Label recentCount,noteCount;
    private Tool clearRecent;

    private void RefreshNotes()
    {
        bool prior=loading;loading=true;
        notesBox.Text=book.Notes;
        notesBox.ReadOnly=book.Failed;
        UpdateMemoryInfo();
        loading=prior;
    }
    private void UpdateMemoryInfo()
    {
        recentCount.Text=book.Failed?"原记忆无法读取，已保留文件":"最近对话   "+book.Count+" / 6 轮";
        clearRecent.Enabled=book.Count>0;
        noteCount.Text=book.NoteCount+" / 32 条";
    }
    private void BuildPersonal()
    {
        var recent=new Card{BackColor=soft,FillColor=soft,Stroke=Color.Transparent};
        recent.SetBounds(0,0,528,82);memoryPage.Controls.Add(recent);
        recent.Paint+=(s,e)=>Glyph(e.Graphics,Mark.Clock,accent,29,29,21);
        recentCount=LabelAt(recent,"",51,13,321,25,10.6f,ink,true);
        LabelAt(recent,"只保留完整问答，清空后仍保留长期记忆。",51,43,347,24,9.4f,muted);
        clearRecent=ActionAt(recent,"清空对话",Mark.Trash,Style.Outline,397,21,115,40);
        clearRecent.Click+=(s,e)=>{
            if(Busy){SetStatus("请先停止当前回复",true);return;}
            if(MessageBox.Show(this,"清空最近的对话记录？长期记忆会保留。","清空对话",MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            try{book.ClearRecent();NewContext();UpdateMemoryInfo();SetStatus("最近对话已清空");}
            catch(UserError ex){SetStatus(ex.Message,true);}
        };
        LabelAt(memoryPage,"长期记忆",0,103,210,23,10.5f,ink,true);
        noteCount=LabelAt(memoryPage,"",360,103,168,23,9.5f,muted);
        noteCount.TextAlign=ContentAlignment.MiddleRight;
        notesBox.Multiline=true;notesBox.AcceptsReturn=true;notesBox.MaxLength=4096;
        notesBox.ScrollBars=ScrollBars.None;notesBox.Font=UiFont(10.4f);
        FieldAt(memoryPage,notesBox,"长期记忆",0,135,528,143,"每行一条，例如「我喜欢简短的回答」");
        CheckAt(memoryPage,memoryToolSwitch,"允许模型调用长期记忆工具",284);
        memoryToolSwitch.CheckedChanged+=Changed;
        Help(memoryPage,"只有你明确要求时才会写入。关闭工具后仍可用「记住…」「读取长期记忆」。",319);
        Help(memoryPage,"本机加密，按服务、模型和密钥分开保存。普通对话可将记忆发给当前模型。",345);
        notesBox.TextChanged+=Changed;
        notesBox.TextChanged+=(s,e)=>{
            int count=notesBox.Lines.Select(line=>line.Trim()).Where(line=>line.Length>0).Distinct().Count();
            noteCount.Text=count+" / 32 条";
            noteCount.ForeColor=count>32?warning:muted;
        };
        CheckAt(commonPage,loginSwitch,"登录 Windows 时启动 Fairy",0);
        Help(commonPage,"登录后收起到托盘。若未启动，请检查 Windows「设置 → 应用 → 启动」。",34);
        CheckAt(commonPage,pairingSwitch,"自动配对工作间壁纸",94);
        Help(commonPage,"主屏使用 CT-003 时自动连接。已配对的工作间会一直沿用原配对。",130);
        commonPage.Paint+=(s,e)=>{Rule(e.Graphics,74);Rule(e.Graphics,175);};
        CheckAt(commonPage,autoWebSwitch,"按需联网搜索与阅读网页",196);
        Help(commonPage,"Fairy 会判断何时需要查资料。说「不要联网」可跳过本次。",231);
        Help(commonPage,"短追问可沿用上一问的公开作品名。DeepSeek Flash 联网可能计费。",257);
        Help(commonPage,"即使关闭自动联网，仍可点地球或输入「联网搜索」加问题。",283);
        Help(commonPage,"长文支持 32,768 个字符。Shift + Enter 换行，Enter 发送。",329);
        loginSwitch.CheckedChanged+=Changed;pairingSwitch.CheckedChanged+=Changed;autoWebSwitch.CheckedChanged+=Changed;
    }
}
