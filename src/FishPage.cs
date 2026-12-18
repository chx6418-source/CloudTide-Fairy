using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

internal sealed partial class FairyInput
{
    private readonly Panel fish=new Panel(),fishCloudPage=new Panel(),fishLocalPage=new Panel(),
        personFishCloud=new Panel(),personFishLocal=new Panel();
    private readonly Selector fishSource=new Selector();
    private readonly TextBox fishKey=new TextBox(),fishServer=new TextBox(),fishLocalKey=new TextBox(),
        fishVoice=new TextBox(),fishLocalVoice=new TextBox(),personFishVoice=new TextBox(),personFishLocalVoice=new TextBox(),
        callerFishKey=new TextBox(),callerFishServer=new TextBox(),callerFishLocalKey=new TextBox();
    private CancellationTokenSource listRequest;

    private void BuildFishPage()
    {
        LabelAt(fish,"Fish Audio S2 Pro",0,0,380,22,10,ink,true);
        fishSource.AccessibleName="Fish 合成服务";
        fishSource.Items.AddRange(new[]{"官方云端   ·   api.fish.audio","本机服务   ·   Fish Speech / GGUF"});
        fishSource.SetBounds(0,29,390,41);fish.Controls.Add(fishSource);
        foreach(var panel in new[]{fishCloudPage,fishLocalPage}){
            panel.SetBounds(0,80,528,194);fish.Controls.Add(panel);
        }
        BuildFishFields(fishCloudPage,false,false,fishKey,null,fishVoice);
        BuildFishFields(fishLocalPage,true,false,fishLocalKey,fishServer,fishLocalVoice);
        fishSource.SelectedIndexChanged+=(s,e)=>{
            if(!loading)StopPreview();
            fishCloudPage.Visible=fishSource.SelectedIndex==0;
            fishLocalPage.Visible=fishSource.SelectedIndex==1;
            Changed(s,e);
        };
        foreach(var box in new[]{fishKey,fishServer,fishLocalKey,fishVoice,fishLocalVoice})
            box.TextChanged+=(s,e)=>{if(!loading)CancelFishList();Changed(s,e);};
        BindAddress(fishServer,fishLocalKey);
        FormClosed+=(s,e)=>CancelFishList();
    }
    private void BuildFishCaller()
    {
        BuildFishFields(personFishCloud,false,true,callerFishKey,null,personFishVoice);
        BuildFishFields(personFishLocal,true,true,callerFishLocalKey,callerFishServer,personFishLocalVoice);
        SharedSpeechField(fishKey,callerFishKey);
        SharedSpeechField(fishServer,callerFishServer);
        SharedSpeechField(fishLocalKey,callerFishLocalKey);
    }
    private void BuildFishFields(Panel page,bool local,bool caller,TextBox key,TextBox server,TextBox id)
    {
        if(local){
            Entry(page,"本机服务地址"+(caller?"  ·  共用":""),server,0,0,312,"http://127.0.0.1:8080/v1/tts");
            Entry(page,"本机密钥  ·  选填",key,326,0,202,"免密时留空",true);
        }else Entry(page,"Fish Audio API 密钥"+(caller?"  ·  共用":""),key,0,0,528,"仅用于 api.fish.audio",true);
        int y=caller?81:77;
        Entry(page,(caller?"角色":"Fairy ")+(local?"本机音色":"云端音色 ID"),id,0,y,390,
            local?"参考 ID 或本机音色名":"填写音色 ID 或粘贴 fish.audio/m/ 链接");
        id.MaxLength=local?1024:512;
        var pick=ActionAt(page,"选音色",Mark.Down,Style.Outline,403,y+29,125,41);
        pick.AccessibleName=local?"选择 Fish 本机音色":"选择 Fish 云端音色";
        var help=LabelAt(page,"",0,y+78,528,23,9.2f,muted);
        Action refresh=()=>{
            bool file=local && server.Text.Trim().TrimEnd('/').EndsWith("/generate",StringComparison.Ordinal);
            pick.Text=file?"选文件":"选音色";
            pick.AccessibleName=file?"选择本机 .s2voice 文件":local?"选择 Fish 本机音色":"选择 Fish 云端音色";
            help.Text=file?"s2.cpp 可选 .s2voice 文件，也可以输入服务端已保存的音色名。":
                local?"使用服务实际端口。支持 /v1/tts、/generate 和 /v1/audio/speech。":
                "云端将收到合成文字和音色 ID。试听和朗读可能产生费用。";
        };
        if(local)server.TextChanged+=(s,e)=>refresh();
        refresh();
        if(caller)Help(page,"服务设置与「朗读」共用，音色只用于这位联系人。",185);
        pick.Click+=(s,e)=>ChooseFish(pick,id,local,caller,1);
        pick.VisibleChanged+=(s,e)=>{if(!pick.Visible)CancelFishList();};
    }
    private void CancelFishList()
    {
        if(listRequest!=null){var prev=listRequest;listRequest=null;prev.Cancel();}
    }
    private async void ChooseFish(Tool button,TextBox id,bool local,bool caller,int page)
    {
        CancelFishList();
        int person=selectedPerson;
        string original=id.Text;
        var request=listRequest=new CancellationTokenSource();
        try{
            var profile=new Settings{FishKey=fishKey.Text.Trim(),FishServer=fishServer.Text.Trim(),FishLocalKey=fishLocalKey.Text.Trim()};
            if(FishService.Endpoint(profile,local).AbsolutePath=="/generate"){
                using(var file=new OpenFileDialog{Title="选择 s2.cpp 已保存的音色",Filter="S2 音色文件|*.s2voice",
                    CheckFileExists=true,RestoreDirectory=true}){
                    if(file.ShowDialog(this)==DialogResult.OK)id.Text=file.FileName;
                }
                return;
            }
            button.Enabled=false;button.Text="读取中…";
            var voices=await Provider.FishVoices(profile,local,page,request.Token);
            if(request.IsCancellationRequested || !button.Visible || id.Text!=original || (caller && selectedPerson!=person))return;
            if(voices.Items.Count==0)throw new UserError("没有可选音色，可手动填入音色 ID。");
            var menu=new ContextMenuStrip{ShowImageMargin=false,Font=UiFont(10),BackColor=field,ForeColor=ink,
                Renderer=new FishMenuStyle()};
            foreach(var voice in voices.Items){
                string item=voice.Title==voice.Id?voice.Id:voice.Title+"    ·    "+voice.Id.Substring(0,Math.Min(10,voice.Id.Length));
                if(item.Length>54)item=item.Substring(0,53)+"…";
                var row=menu.Items.Add(item.Replace("&","&&"),null,(sender,args)=>{
                    if(id.Visible && (!caller || selectedPerson==person))id.Text=voice.Id;
                });
                row.ToolTipText=voice.Id;row.Padding=new Padding(8,4,10,4);
            }
            if(page>1 || voices.Next){
                menu.Items.Add(new ToolStripSeparator());
                if(page>1)menu.Items.Add("上一页",null,(s,e)=>ChooseFish(button,id,local,caller,page-1));
                if(voices.Next)menu.Items.Add("下一页",null,(s,e)=>ChooseFish(button,id,local,caller,page+1));
            }
            menu.Closed+=(s,e)=>{
                if(IsHandleCreated && !Disposing)BeginInvoke((Action)menu.Dispose);
                else menu.Dispose();
            };
            button.Enabled=true;
            menu.Show(button,new Point(button.Width,button.Height),ToolStripDropDownDirection.BelowLeft);
        }catch(OperationCanceledException){}
        catch(Exception ex){if(!request.IsCancellationRequested)SetStatus(Explain(ex),true);}
        finally{
            if(listRequest==request)listRequest=null;
            if(!button.IsDisposed){button.Enabled=true;button.Text=local && fishServer.Text.Trim().TrimEnd('/').EndsWith("/generate",StringComparison.Ordinal)?"选文件":"选音色";}
            request.Dispose();
        }
    }
    private sealed class FishMenuStyle:ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(field);}
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
            using(var b=new SolidBrush(e.Item.Selected?soft:field))e.Graphics.FillRectangle(b,0,0,e.Item.Width,e.Item.Height);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            e.TextColor=e.Item.Selected?accent:ink;base.OnRenderItemText(e);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
            using(var p=new Pen(edge))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
        }
    }
}
