using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Text;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class FairyInput {
    private Form library;
    private CancellationTokenSource cacheWork;
    private string cacheState="";
    private static string When(long ticks){return ticks==0?"—":new DateTime(ticks).ToString("yyyy.MM.dd HH:mm");}
    private static string Ms(int ms){return ms<0?"—":ms.ToString("N0")+" ms";}
    private static bool Yes(Form host,string text){
        return MessageBox.Show(host,text,"Fairy · 确认",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK;
    }
    private static ComboBox Choice(Control parent,string[] labels,int x,int y,int w){
        var f=new Selector{Font=UiFont(10),ItemHeight=29};
        f.SetBounds(x,y,w,35);f.Items.AddRange(labels);f.SelectedIndex=0;parent.Controls.Add(f);return f;
    }
    private static CheckBox Flag(Control parent,string label,bool value,int x,int y,int w){
        var b=new Switch{Checked=value,Text=label,Font=UiFont(10),ForeColor=ink};
        b.SetBounds(x,y,w,36);parent.Controls.Add(b);return b;
    }
    private void OpenLibrary(){
        if(library!=null && !library.IsDisposed){
            library.WindowState=FormWindowState.Normal;library.Show();library.Activate();return;
        }
        var f=library=new Form{Text="Fairy   ·   记忆与状态中心",BackColor=dark,ForeColor=ink,Font=UiFont(10),
            StartPosition=FormStartPosition.CenterScreen,ClientSize=new Size(830,578),FormBorderStyle=FormBorderStyle.FixedSingle,
            AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),MaximizeBox=false,Icon=Icon};
        var panel=new Panel{BackColor=dark,AutoScroll=true};panel.SetBounds(0,68,830,510);f.Controls.Add(panel);
        var service=new Panel{BackColor=dark,Visible=false};service.Bounds=panel.Bounds;f.Controls.Add(service);
        var header=new Panel{BackColor=rail,Dock=DockStyle.Top,Height=65};f.Controls.Add(header);
        LabelAt(header,"FAIRY   /   工作间",24,0,218,65,13,ink,true);
        var left=ActionAt(header,"记忆管理",Mark.Chat,Style.Chip,253,12,150,40);
        var right=ActionAt(header,"运行状态",Mark.Clock,Style.Chip,414,12,150,40);
        var link=LabelAt(header,"",598,0,208,65,10,mint);
        link.TextAlign=ContentAlignment.MiddleRight;
        Action<bool> select=monitor=>{
            panel.Visible=!monitor;service.Visible=monitor;
            left.Active=!monitor;right.Active=monitor;left.Invalidate();right.Invalidate();
        };
        left.Click+=(s,e)=>select(false);right.Click+=(s,e)=>select(true);select(false);
        var source=settings;
        var people=PhoneContact.DirectoryEntries(settings.Contacts).ToList();
        var who=Choice(panel,new[]{"Fairy"}.Concat(people.Select(x=>x.DisplayName)).ToArray(),24,19,196);
        var category=Choice(panel,new[]{"长期记忆","最近对话","候选记忆","约定与跟进"},230,19,155);
        var search=new TextBox{Font=UiFont(10)};
        FieldAt(panel,search,"查找记忆",396,14,312,36,"搜索当前角色的内容");
        var reload=ActionAt(panel,"刷新",Mark.Refresh,Style.Ghost,714,14,92,36);
        var dates=LabelAt(panel,"",24,55,782,26,9.2f,muted);
        var rows=new ListBox{BackColor=field,ForeColor=ink,Font=UiFont(10),BorderStyle=BorderStyle.None,
            IntegralHeight=false,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=34,HorizontalScrollbar=false};
        rows.SetBounds(24,91,382,288);panel.Controls.Add(rows);
        rows.DrawItem+=(s,e)=>{
            if(e.Index<0||e.Index>=rows.Items.Count)return;
            bool active=(e.State&DrawItemState.Selected)!=0;
            using(var fill=new SolidBrush(active?RGB(0x20435b):field))e.Graphics.FillRectangle(fill,e.Bounds);
            var area=Rectangle.Inflate(e.Bounds,-10,0);
            TextRenderer.DrawText(e.Graphics,rows.Items[e.Index].ToString(),rows.Font,area,active?accent:ink,Txt);
        };
        var editor=new TextBox{Multiline=true,AcceptsReturn=false,MaxLength=512,Font=UiFont(10.5f),ScrollBars=ScrollBars.Vertical};
        FieldAt(panel,editor,"记忆内容",424,91,382,125,"选一条记录，或直接输入新记忆");
        var kind=Choice(panel,MemoryBook.Kinds,424,231,162);
        var pin=Flag(panel,"置顶",false,609,225,132);
        var timed=Flag(panel,"设置到期日",false,424,267,157);
        var expiry=new DateTimePicker{Format=DateTimePickerFormat.Short,Value=DateTime.Today.AddMonths(1),Enabled=false};
        expiry.SetBounds(601,272,185,32);expiry.Visible=false;panel.Controls.Add(expiry);
        timed.CheckedChanged+=(s,e)=>expiry.Visible=expiry.Enabled=timed.Checked;
        var add=ActionAt(panel,"新增",Mark.Next,Style.Outline,424,321,96,39);
        var save=ActionAt(panel,"保存",Mark.Save,Style.Main,529,321,140,39);
        var drop=ActionAt(panel,"删除",Mark.Trash,Style.Danger,679,321,127,39);
        var hintText=LabelAt(panel,"",24,386,782,42,9.35f,muted);
        var backup=ActionAt(panel,"加密备份",Mark.Lock,Style.Outline,24,443,127,38);
        var restore=ActionAt(panel,"恢复备份",Mark.Undo,Style.Outline,163,443,127,38);
        var export=ActionAt(panel,"导出文本",Mark.Copy,Style.Ghost,300,443,125,38);
        var auto=Flag(panel,"本机提取候选，确认后写入",dailyOptions.candidates,478,444,330);
        MemoryBook target=null;var shown=new List<MemoryBook.Tag>();
        string original=null,selectedCandidate=null;
        Action<Action> safe=fn=>{
            try{fn();}
            catch(Exception ex){hintText.Text=ex is UserError?ex.Message:"无法处理该文件。请检查文件、账号和读写权限。";}
        };
        Action blank=()=>{
            original=null;selectedCandidate=null;pin.Checked=timed.Checked=false;
            expiry.Value=DateTime.Today.AddMonths(1);kind.SelectedIndex=0;editor.Text="";
        };
        Action show=()=>{
            blank();var index=rows.SelectedIndex;if(index<0||index>=shown.Count)return;
            var item=shown[index];editor.Text=item.Text;
            if(category.SelectedIndex==0 || category.SelectedIndex==3)original=item.Kind=="临时"?null:item.Text;
            if(category.SelectedIndex==2)selectedCandidate=item.Text;
            pin.Checked=item.Pin;kind.SelectedIndex=Math.Max(0,Array.IndexOf(MemoryBook.Kinds,item.Kind));
            if(item.Until!=0){timed.Checked=true;expiry.Value=new DateTime(item.Until,DateTimeKind.Utc).ToLocalTime().AddDays(-1);}
        };
        Action refresh=()=>{
            if(settings!=source){f.Close();return;}
            target=ProfileBook(who.SelectedIndex==0?null:people[who.SelectedIndex-1]);
            var info=target.Timeline;
            int tab=category.SelectedIndex;
            dates.Text="首次   "+When(info.First)+"      最近   "+When(info.Last)+"      通话   "+info.Visits+" 次      近期   "+target.Count+"/"+target.Limit+"      长期   "+target.NoteCount+"/32";
            var items=target.Entries().ToList();
            if(tab==1)items=target.History().AsEnumerable().Reverse().Select(t=>new MemoryBook.Tag{Text=t.Question+"\r\n\r\n"+t.Answer,Kind="对话"}).ToList();
            if(tab==2)items=info.Candidates.Select(x=>new MemoryBook.Tag{Text=x,Kind="候选"}).ToList();
            if(tab==3){
                items.RemoveAll(x=>x.Kind!="约定"&&x.Kind!="重要日期"&&x.Kind!="待跟进");
                if(info.Follow!="")items.Insert(0,new MemoryBook.Tag{Kind="临时",Text=new DateTime(info.FollowDate).ToString("MM月dd日")+" "+info.Follow});
                if(info.Message!="")items.Insert(0,new MemoryBook.Tag{Kind="临时",Text="留言 · "+info.Message});
            }
            shown=items.Where(i=>i.Text.IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToList();
            rows.BeginUpdate();rows.Items.Clear();
            foreach(var item in shown)rows.Items.Add((item.Pin?"★  ":"")+item.Kind+"    "+item.Text.Split('\n')[0].Trim());
            rows.EndUpdate();editor.ReadOnly=tab==1;
            save.Text=tab==2?"确认写入":"保存记忆";save.Enabled=tab!=1;add.Enabled=tab!=1;
            drop.Text=tab==1?"清空近期":tab==2?"忽略":"删除";
            hintText.Text=target.Failed?"记忆文件无法读取，已停止写入。":(shown.Count==0?"暂无匹配记录。  ":"")+new[]{"相近标点、空格和大小写重复会合并。置顶优先，过期后不再使用。","仅显示能放入当前上下文的近期问答。清空近期也会移除话题和候选。","候选仅在本机整理，不会自动成为长期记忆。","临时跟进来自近期对话。可保存为长期约定，或清除临时跟进。"}[tab];
            if(shown.Count>0)rows.SelectedIndex=0;else blank();
        };
        rows.SelectedIndexChanged+=(s,e)=>show();
        who.SelectedIndexChanged+=(s,e)=>safe(refresh);category.SelectedIndexChanged+=(s,e)=>safe(refresh);
        search.TextChanged+=(s,e)=>safe(refresh);reload.Click+=(s,e)=>safe(refresh);
        add.Click+=(s,e)=>{category.SelectedIndex=0;rows.ClearSelected();blank();editor.Focus();};
        Func<MemoryBook> writable=()=>{
            if(dirty||Busy||source!=settings||mailPlay!=null)throw new UserError("请先保存设置并结束当前操作。");
            var fresh=ProfileBook(who.SelectedIndex==0?null:people[who.SelectedIndex-1]);
            if(fresh.Failed)throw new UserError("无法读取原记忆。");
            return fresh;
        };
        Action changed=()=>{RefreshNotes();refresh();hintText.Text="已在本机加密保存。";};
        save.Click+=(s,e)=>safe(()=>{
            var b=writable();
            b.Edit(original,new MemoryBook.Tag{Text=editor.Text.Replace("\r","").Replace("\n"," "),Kind=kind.Text,Pin=pin.Checked,
                Until=timed.Checked?expiry.Value.Date.AddDays(1).ToUniversalTime().Ticks:0},selectedCandidate);
            changed();
        });
        drop.Click+=(s,e)=>safe(()=>{
            if(rows.SelectedIndex<0 && category.SelectedIndex!=1)return;
            if(!Yes(f,category.SelectedIndex==1?"确认清空该角色的全部最近对话及候选？":"确认移除这条记录？"))return;
            var b=writable();
            if(category.SelectedIndex==1)b.ClearRecent();
            else if(original==null&&selectedCandidate==null)b.DropFollow(editor.Text.StartsWith("留言 · "));
            else b.Edit(original,null,selectedCandidate);
            changed();
        });
        backup.Click+=(s,e)=>safe(()=>{
            using(var dialog=new SaveFileDialog{Filter="Fairy 加密备份|*.fairy",FileName="Fairy-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".fairy"}){
                if(dialog.ShowDialog(f)==DialogResult.OK){writable().Backup(dialog.FileName);hintText.Text="备份完成，仅支持当前 Windows 用户和对应模型、角色恢复。";}
            }
        });
        restore.Click+=(s,e)=>safe(()=>{
            using(var dialog=new OpenFileDialog{Filter="Fairy 加密备份|*.fairy"}){
                if(dialog.ShowDialog(f)==DialogResult.OK && Yes(f,"备份将覆盖当前角色的近期、长期及候选记忆，确认恢复？")){
                    writable().Restore(dialog.FileName);changed();
                }
            }
        });
        export.Click+=(s,e)=>safe(()=>{
            if(!Yes(f,"所选角色的长期记忆将以可读文本保存，任何能访问该文件的人都可以查看。继续？"))return;
            using(var dialog=new SaveFileDialog{Filter="文本|*.txt",FileName="Fairy-长期记忆.txt"}){
                if(dialog.ShowDialog(f)==DialogResult.OK){File.WriteAllText(dialog.FileName,writable().Notes,Encoding.UTF8);hintText.Text="长期记忆已导出，请妥善保管。";}
            }
        });
        safe(refresh);

        var blocks=new List<Label>();
        string[] titles={"连接与会话","服务与朗读","请求与缓存","记忆与上下文"};
        for(int i=0;i<4;i++){
            int x=24+398*(i%2), y=15+137*(i/2);
            var card=new Card{BackColor=soft,FillColor=soft,Stroke=Color.Transparent};
            card.SetBounds(x,y,384,126);service.Controls.Add(card);
            LabelAt(card,titles[i],15,7,350,26,10,accent,true);
            blocks.Add(LabelAt(card,"",15,34,360,86,9.3f,ink));
        }
        var economize=Flag(service,"节能 · 本机语音空闲 60 秒释放",dailyOptions.economy,24,298,360);
        var emotion=Flag(service,"按语气调整语速和停顿",dailyOptions.emotion,424,298,382);
        var tools=Flag(service,"让模型建议桌面操作，执行前确认",dailyOptions.tools,24,343,360);
        var phrases=ActionAt(service,"预存常用语",Mark.Play,Style.Outline,424,343,155,38);
        var halt=ActionAt(service,"停止当前任务",Mark.Stop,Style.Outline,595,343,211,38);
        var cached=LabelAt(service,"",24,394,784,39,9.5f,mint);
        LabelAt(service,"仅显示本机观测值。网络中断会重连壁纸，已发出的对话不会自动重发。",24,439,782,38,9.5f,muted);
        EventHandler persist=(s,e)=>{
            var next=new Options{economy=economize.Checked,emotion=emotion.Checked,candidates=auto.Checked,tools=tools.Checked};
            try{
                SettingsStore.WriteProtected(ChoicesFile,next);dailyOptions=next;ApplyChoices();
                if(dailyOptions.economy&&!Busy&&cacheWork==null)CosyVoice.Stop();
            }catch{MessageBox.Show(f,"设置未保存，请检查本机目录权限。");}
        };
        foreach(var b in new[]{auto,economize,emotion,tools})b.CheckedChanged+=persist;
        halt.Click+=(s,e)=>{if(cacheWork!=null)cacheWork.Cancel();CancelAll();modelResult="已停止";};
        phrases.Click+=(s,e)=>WarmPhrases(f);
        int pulses=0;
        Action update=()=>{
            if(settings!=source){f.Close();return;}
            bool active=serviceReady&&linked&&((DateTime.UtcNow-lastWall).TotalSeconds<55||(DateTime.UtcNow-lastDesk).TotalSeconds<15||(DateTime.UtcNow-lastPoll).TotalSeconds<8);
            link.Text=active?"●   壁纸在线":linked?"已配对  ·  等待壁纸":"等待配对";
            link.ForeColor=active?mint:muted;
            if(!service.Visible)return;
            blocks[0].Text="后台服务    "+(serviceReady?"本机端口就绪":"等待重试")+"\n对话模型    "+(settings.Model==""?"未配置":modelResult)+
                "\n联网搜索    "+(WebSearch.Supported(settings)?webResult:"未配置")+"\n语音输入    "+(settings.UseMicrophone?asrResult:"未开启");
            blocks[1].Text="朗读    "+settings.Mode+"   "+speechResult+"\nCosyVoice    "+(CosyVoice.Preparing?"预热中":CosyVoice.ReadyFor(settings.CosyVoiceRoot)?"已就绪":"未预热")+
                "\nFish    "+(settings.Mode!=OutputMode.Fish?"未选用":settings.FishLocal?"本机 · "+speechResult:"云端 · "+speechResult)+
                "\n首字   "+Ms(VoiceDesk.First)+"       首音   "+Ms(VoiceDesk.Sound);
            blocks[2].Text="今日   "+VoiceDesk.Summary()+"\n模型前缀命中率    "+profileUsage.Percent+
                "\n命中   "+profileUsage.Hits.ToString("N0")+"     未命中   "+(profileUsage.Input-profileUsage.Hits).ToString("N0")+
                "\n本次运行输入    "+profileUsage.Input.ToString("N0")+" tokens";
            blocks[3].Text=(book.Failed?"记忆读取失败":"Fairy    "+book.Count+" 条近期    "+book.NoteCount+" 条长期")+
                "\n近期与记忆共约 "+(book.History().Sum(t=>t.Question.Length+t.Answer.Length)+book.Notes.Length).ToString("N0")+" 字符"+
                "\n最近读取    "+When(MemoryBook.LastRead.Ticks)+"\n最近写入    "+When(MemoryBook.LastWrite.Ticks);
            phrases.Text=cacheWork!=null?"取消预存":"预存常用语";
            if(pulses++%5==0||cacheWork!=null||cacheState!="")cached.Text=cacheState!=""?cacheState:
                "当前音色已预存 "+VoiceDesk.Lines.Count(line=>VoiceDesk.Cached(settings,line))+" / 6 句。更换音色后自动跳过旧缓存。";
        };
        var ticker=new System.Windows.Forms.Timer{Interval=900};
        ticker.Tick+=(s,e)=>update();service.VisibleChanged+=(s,e)=>{if(service.Visible)update();};
        f.FormClosed+=(s,e)=>{ticker.Dispose();if(library==f)library=null;};
        f.Show();update();ticker.Start();
    }
    private async void WarmPhrases(Form host){
        if(cacheWork!=null){cacheWork.Cancel();return;}
        if(Busy||dirty||mailPlay!=null||previewRequest!=null||settings.Mode==OutputMode.Silent){cacheState="请保存有效的朗读设置并结束当前操作。";return;}
        var profile=settings;
        var r=cacheWork=new CancellationTokenSource();
        try{
            profile.ValidateSpeech();
            var lines=VoiceDesk.Lines.Where(s=>!VoiceDesk.Cached(profile,s)).ToArray();
            if(lines.Length==0){cacheState="六句已就绪。";return;}
            if(!Yes(host,"按当前音色合成 "+lines.Length+" 句固定短语并在本机加密保存。云端服务可能收费。继续？"))return;
            int i=0;
            foreach(string phrase in lines){
                if(profile!=settings || dirty || Busy)break;
                cacheState="正在预存 "+(++i)+" / "+lines.Length;
                await Task.Run(()=>VoiceDesk.Synthesize(profile,phrase,false,r.Token),r.Token);
            }
            cacheState="已预存 "+VoiceDesk.Lines.Count(s=>VoiceDesk.Cached(profile,s))+" / 6 句";
        }catch(OperationCanceledException){cacheState="预存已停止。";}
        catch(Exception ex){cacheState=Explain(ex);}
        finally{cacheWork=null;r.Dispose();VoiceDesk.Flush();}
    }
}
