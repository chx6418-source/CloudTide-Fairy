using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class FairyInput
{
    private readonly Panel bar=new Panel(),windows=new Panel(),api=new Panel(),custom=new Panel(),off=new Panel();
    private readonly Panel cosy=new Panel();
    private readonly TextBox cosyRoot=new TextBox();
    private readonly CheckBox startupCosy=new Switch(),prewarmCosy=new Switch(),keepCosy=new Switch();
    private readonly ComboBox mode=new ComboBox(), installed=new Selector();
    private readonly ComboBox effort=new Selector{Name="reasoningEffort",AccessibleName="思考强度"};
    private string[] levels;
    private Label effortHint;
    private readonly CheckBox microphone=new Switch();
    private readonly TextBox chatUrl = new TextBox(), modelName = new TextBox(), chatKey = new TextBox(),
        persona = new TextBox(), speechUrl = new TextBox(), speechModel = new TextBox(), speechKey = new TextBox(),
        speechVoice = new TextBox(), localUrl = new TextBox(), options = new TextBox(),
        asrUrl = new TextBox(), asrModel = new TextBox(), asrKey = new TextBox();
    private readonly Tool preview=new Tool();
    private readonly Tool[] choices=new Tool[6];
    private readonly Tool[] modelTabs=new Tool[3];
    private readonly TextBox dialogueExamples=new TextBox();
    private bool loading, dirty;
    private Label cacheSummary,cacheDetail;
    private PromptUsage profileUsage=new PromptUsage();
    private void ShowUsage(PromptUsage turn)
    {
        if(turn==null)profileUsage=new PromptUsage();
        else profileUsage.Include(turn);
        cacheSummary.Text=profileUsage.Input==0?"等待统计":
            "本次运行  "+profileUsage.Percent+"    "+profileUsage.Hits.ToString("N0")+" / "+profileUsage.Input.ToString("N0");
        cacheDetail.Text=turn==null?"模型返回用量后显示命中率和命中的输入 token 数。":
            turn.Input==0?"本轮未收到缓存统计，未计入累计值。":
            "上一轮  "+turn.Percent+"    命中 "+turn.Hits.ToString("N0")+" / "+turn.Input.ToString("N0")+" 个输入 token"+
                (turn.Requests>1?"    共 "+turn.Requests+" 次请求":"");
    }
    private void Changed(object sender,EventArgs e)
    {
        if(loading) return;
        dirty=true;
        SetStatus("设置尚未保存",true);
    }
    private void Entry(Control panel,string label,TextBox box,int x,int y,int width,string cue,bool secret=false)
    {
        LabelAt(panel,label,x,y,width,22,10,ink,true);
        box.Font=UiFont(10.5f);
        box.MaxLength=4096;
        FieldAt(panel,box,label,x,y+29,width,41,cue,secret);
    }
    private static void CheckAt(Panel panel,CheckBox check,string text,int y)
    {
        check.SetBounds(0,y,528,32);check.Text=text;
        check.Font=UiFont(10.6f,true);check.AccessibleName=text;panel.Controls.Add(check);
    }
    private static void Help(Control panel,string text,int y)
    {
        LabelAt(panel,text,0,y,528,24,9.3f,muted);
    }
    private void BindAddress(TextBox address,TextBox key)
    {
        address.TextChanged += (s,e) => {
            if (loading || key.TextLength==0) return;
            key.Clear(); SetStatus("地址已更改，请重新填写对应的密钥",true);
        };
    }
    private void BuildDialogueEditor(Panel panel,TextBox box,bool examples)
    {
        string title=examples?"对话示例":"对话风格";
        LabelAt(panel,examples?"用几段问答示范你喜欢的语气":"希望 Fairy 怎样和你聊天",0,0,360,32,10.4f,ink,true);
        var reset=ActionAt(panel,"恢复默认",Mark.Undo,Style.Ghost,416,0,112,32);
        reset.AccessibleName="恢复默认"+title;
        reset.Click+=(s,e)=>{
            box.Text=examples?Settings.DefaultExamples:Settings.DefaultPersona;
            box.SelectionStart=0;box.ScrollToCaret();
        };
        box.Multiline=true;box.AcceptsReturn=true;box.ScrollBars=ScrollBars.Vertical;
        box.MaxLength=2048;box.Font=UiFont(10.6f);
        FieldAt(panel,box,title,0,41,528,226,examples?"留空即可停用示例":"填写称呼、语气和回应习惯");
        Help(panel,examples?"示例随普通对话发给模型，不计入历史。清空并保存即可停用。":
            "保存后从下一条消息生效。联网查资料时只使用内置语气。",280);
    }
    private void SetEffortOptions(string selected)
    {
        bool official=Settings.IsDeepSeek(chatUrl.Text.Trim());
        var next=official?Settings.DeepSeekLevels:Settings.CompatibleLevels;
        if(levels==next && selected==null)return;
        levels=next;
        effort.BeginUpdate();
        try{
            effort.Items.Clear();
            effort.Items.AddRange(official?new[]{"自动","关闭","低","高","最高"}:
                new[]{"自动","关闭","最低","低","中","高","超高","最高"});
            effort.SelectedIndex=Math.Max(0,Array.IndexOf(levels,selected??""));
        }finally{effort.EndUpdate();}
    }
    private void DescribeEffort()
    {
        if(effort.SelectedIndex<0)return;
        string level=levels[effort.SelectedIndex];
        bool official=levels==Settings.DeepSeekLevels;
        effortHint.Text=level==""?(official?"工具和搜索关闭思考，其他按模型默认。":"跟随服务商默认，不附加强度参数。"):
            level=="none"?(official?"关闭思考，优先快速回复。":"发送 none，需模型支持。"):
            level=="low"?"低强度，适合日常对话。":
            level=="minimal"?"发送 minimal，适合简单任务。":
            level=="medium"?"发送 medium，兼顾速度和推理。":
            "强度越高，耗时和费用可能越高。";
    }
    private void BuildModelSettings()
    {
        var strip=new Card{BackColor=field,FillColor=field,Stroke=edge};
        strip.SetBounds(0,0,528,46);model.Controls.Add(strip);
        var sections=new[]{new Panel(),new Panel(),new Panel()};
        var names=new[]{"服务与缓存","对话风格","对话示例"};
        Action<int> select=n=>{
            for(int i=0;i<sections.Length;i++){
                modelTabs[i].Active=i==n;modelTabs[i].Invalidate();
                sections[i].Visible=i==n;
            }
        };
        for(int i=0;i<sections.Length;i++){
            int n=i;
            sections[i].SetBounds(0,61,528,315);model.Controls.Add(sections[i]);
            modelTabs[i]=ActionAt(strip,names[i],Mark.None,Style.Chip,5+173*i,5,172,36);
            modelTabs[i].Click+=(s,e)=>select(n);
        }
        var apiPage=sections[0];
        Entry(apiPage,"服务地址",chatUrl,0,0,528,"https://example.org/v1");
        var note=LabelAt(apiPage,"OpenAI 兼容  ·  远程服务须用 HTTPS",202,0,326,22,9.2f,muted);
        note.TextAlign=ContentAlignment.MiddleRight;note.BringToFront();
        Entry(apiPage,"模型名称",modelName,0,82,253,"服务商提供的模型 ID");
        Entry(apiPage,"API 密钥",chatKey,267,82,261,"免密服务可留空",true);
        LabelAt(apiPage,"思考强度",0,168,78,41,10,ink,true);
        effort.SetBounds(86,168,136,41);
        apiPage.Controls.Add(effort);
        effortHint=LabelAt(apiPage,"",238,168,290,41,9.3f,muted);
        effort.SelectedIndexChanged+=(s,e)=>{DescribeEffort();Changed(s,e);};
        chatUrl.TextChanged+=(s,e)=>{if(!loading)SetEffortOptions(null);};
        apiPage.Paint+=(s,e)=>Rule(e.Graphics,228);
        LabelAt(apiPage,"输入缓存",0,244,94,24,10,ink,true);
        cacheSummary=LabelAt(apiPage,"",96,244,432,24,10,accent,true);
        cacheSummary.TextAlign=ContentAlignment.MiddleRight;
        cacheDetail=LabelAt(apiPage,"",0,278,528,24,9.3f,muted);
        ShowUsage(null);
        BuildDialogueEditor(sections[1],persona,false);
        BuildDialogueEditor(sections[2],dialogueExamples,true);
        select(0);
    }
    private void BuildSettings()
    {
        BuildModelSettings();
        LabelAt(voice,"朗读方式",0,0,236,24,10,ink,true);
        var strip=new Card{BackColor=field,FillColor=field,Stroke=edge};
        strip.SetBounds(0,31,528,48);voice.Controls.Add(strip);
        // Keep the selection in one place across form loading and keyboard navigation.
        mode.Visible=false;voice.Controls.Add(mode);
        string[] titles={"Windows","兼容 API","本地 HTTP","关闭","CosyVoice3","Fish Audio"};
        // Keep persisted mode numbers stable while placing "off" last.
        int[] order={0,4,5,1,2,3};
        int[] cuts={5,96,202,297,376,471,523};
        mode.Items.AddRange(titles);
        for(int i=0;i<order.Length;i++) {
            int pos=i,n=order[i];
            choices[n]=ActionAt(strip,titles[n],Mark.None,Style.Chip,cuts[i],5,cuts[i+1]-cuts[i],38);
            choices[n].Click+=(s,e)=>mode.SelectedIndex=n;
            choices[n].KeyDown+=(s,e)=>{
                if(e.KeyCode!=Keys.Right && e.KeyCode!=Keys.Left)return;
                int next=order[(pos+(e.KeyCode==Keys.Right?1:order.Length-1))%order.Length];
                mode.SelectedIndex=next;choices[next].Focus();e.SuppressKeyPress=true;
            };
        }
        foreach(var section in new[]{windows,api,custom,off,cosy,fish}){
            section.SetBounds(0,102,528,274);voice.Controls.Add(section);
        }
        BuildFishPage();
        LabelAt(windows,"本机语音",0,0,232,22,10,ink,true);
        installed.AccessibleName="Windows 语音";installed.SetBounds(0,30,390,42);
        windows.Controls.Add(installed);
        try { foreach(string name in Audio.Voices()) installed.Items.Add(name); }
        catch(Exception) { }
        var wave=new Picture();
        wave.SetBounds(0,93,528,123);
        wave.Paint+=(s,e)=>Sample(e.Graphics,preview.Text=="停止试听");
        preview.TextChanged+=(s,e)=>{
            preview.Symbol=preview.Text=="停止试听"?Mark.Stop:Mark.Play;
            preview.Invalidate();wave.Invalidate();
        };
        windows.Controls.Add(wave);
        Help(windows,installed.Items.Count==0?"未找到可用的本机语音，请安装 Windows 语言包或选择其他方式。":
            "使用已安装的 Windows 语音分句朗读。声音在本机合成。",232);
        Entry(api,"服务地址",speechUrl,0,0,390,"https://example.org/v1/audio/speech");
        Entry(api,"语音模型",speechModel,0,83,253,"模型 ID");
        Entry(api,"音色 ID",speechVoice,267,83,261,"服务商提供的音色");
        Entry(api,"独立密钥",speechKey,0,166,528,"免密服务可留空",true);
        Help(api,"试听文字和回复分句会发送给语音服务。需返回 16 位 PCM WAV。",248);
        Entry(custom,"本机服务地址",localUrl,0,0,390,"http://127.0.0.1:9880/tts");
        LabelAt(custom,"附加参数",0,89,220,22,10,ink,true);
        LabelAt(custom,"JSON",480,89,48,22,9,muted).TextAlign=ContentAlignment.MiddleRight;
        options.Multiline=true;options.MaxLength=4096;options.Font=new Font("Consolas",10.8f);
        FieldAt(custom,options,"附加 JSON 参数",0,119,528,90,"{}");
        Help(custom,"先启动本地服务。扩展自动加入 text 字段，只需要文本时可填 {}。",221);
        Help(custom,"仅支持本机 POST 请求，服务需直接返回 16 位 PCM WAV。",248);
        Entry(cosy,"CosyVoice3 安装目录",cosyRoot,0,0,390,"包含 .venv 和 default_voice.json 的目录");
        Help(cosy,"使用本机默认参考音。请选择可信目录，扩展会运行其中的 Python。",76);
        CheckAt(cosy,startupCosy,"开机预热  ·  登录时随扩展加载语音模型",108);
        CheckAt(cosy,prewarmCosy,"唤醒预热  ·  切到 Fairy 或双击键盘时加载",146);
        CheckAt(cosy,keepCosy,"空闲时保持模型就绪",184);
        Help(cosy,"保持就绪会持续占用显存。关闭后，空闲 5 分钟自动释放。",221);
        Help(cosy,"切回 Z 会等本轮朗读结束再释放。静音会停止朗读并释放模型。",247);
        startupCosy.CheckedChanged+=Changed;
        prewarmCosy.CheckedChanged+=Changed;keepCosy.CheckedChanged+=Changed;
        var quiet=new Picture();quiet.SetBounds(0,0,528,257);
        quiet.Paint+=(s,e)=>{
            Glyph(e.Graphics,Mark.Silent,muted,264,75,36);
            Caption(e.Graphics,"仅显示文字回复",UiFont(13,true),ink,new Rectangle(0,110,528,36),true);
            Caption(e.Graphics,"随时可以在这里重新开启朗读。",UiFont(10.5f),muted,new Rectangle(0,151,528,28),true);
        };
        off.Controls.Add(quiet);
        ActionAt(voice,"试听",Mark.Play,Style.Outline,403,131,125,41,preview);
        preview.Click+=(s,e)=>Preview();
        mode.SelectedIndexChanged+=(s,e)=>{
            if(!loading && previewRequest!=null && page==2) StopPreview();
            int selection=mode.SelectedIndex;
            for(int i=0;i<choices.Length;i++) {
                choices[i].Active=i==selection;
                choices[i].Invalidate();
            }
            windows.Visible=selection==0;api.Visible=selection==1;custom.Visible=selection==2;off.Visible=selection==3;
            cosy.Visible=selection==(int)OutputMode.CosyVoice3;
            fish.Visible=selection==(int)OutputMode.Fish;
            preview.Enabled=selection!=3 && (selection!=0 || installed.Items.Count>0);
            preview.Visible=selection!=3;preview.BringToFront();
        };
        CheckAt(input,microphone,"按住说话",0);
        Help(input,"松开按钮后，录音将发送到下方服务转写。核对文字后再发送给模型。",35);
        input.Paint+=(s,e)=>Rule(e.Graphics,79);
        Entry(input,"转写地址",asrUrl,0,101,528,"https://example.org/v1/audio/transcriptions");
        Entry(input,"转写模型",asrModel,0,191,253,"模型 ID");
        Entry(input,"独立密钥",asrKey,267,191,261,"免密服务可留空",true);
        var privacy=new Card{BackColor=soft,FillColor=soft,Stroke=Color.Transparent};
        privacy.SetBounds(0,290,528,82);input.Controls.Add(privacy);
        privacy.Paint+=(s,e)=>Glyph(e.Graphics,Mark.Lock,accent,28,28,19);
        LabelAt(privacy,"录音仅保留在内存中",48,14,461,25,10.4f,ink,true);
        LabelAt(privacy,"单次最长 30 秒。把鼠标移出说话按钮再松开即可取消。",48,43,461,24,9.5f,muted);
        foreach(var box in new[]{chatUrl,chatKey,modelName,persona,dialogueExamples,speechUrl,speechModel,speechVoice,
            speechKey,localUrl,options,cosyRoot,asrUrl,asrKey,asrModel}) box.TextChanged+=Changed;
        mode.SelectedIndexChanged+=Changed; installed.SelectedIndexChanged+=Changed;
        microphone.CheckedChanged+=Changed;
        BindAddress(chatUrl,chatKey);BindAddress(speechUrl,speechKey);BindAddress(asrUrl,asrKey);
        bar.SetBounds(RailWidth+26,468,528,58);
        bar.Paint+=(s,e)=>Rule(e.Graphics,0);
        Controls.Add(bar);
        ActionAt(bar,"清除配置",Mark.Trash,Style.Danger,0,15,112,42).Click+=(s,e)=>ResetSettings();
        ActionAt(bar,"撤销更改",Mark.Undo,Style.Ghost,259,15,114,42).Click+=(s,e)=>{
            StopPreview();FillSettings();SetStatus("已恢复上次保存的设置");
        };
        ActionAt(bar,"保存全部设置",Mark.Save,Style.Main,383,15,145,42).Click+=(s,e)=>SaveSettings();
    }
    private void FillSettings()
    {
        loading=true;
        chatUrl.Text=settings.ChatUrl; modelName.Text=settings.Model; chatKey.Text=settings.ChatKey;
        SetEffortOptions(settings.ReasoningEffort);
        persona.Text=settings.Persona;
        dialogueExamples.Text=settings.Examples;
        mode.SelectedIndex=(int)settings.Mode;
        int found=installed.Items.IndexOf(settings.VoiceName);
        installed.SelectedIndex=found>=0 ? found : installed.Items.Count>0 ? 0 : -1;
        speechUrl.Text=settings.SpeechUrl; speechKey.Text=settings.SpeechKey;
        speechModel.Text=settings.SpeechModel; speechVoice.Text=settings.SpeechVoice;
        fishSource.SelectedIndex=settings.FishLocal?1:0;
        fishServer.Text=settings.FishServer;fishLocalKey.Text=settings.FishLocalKey;
        fishVoice.Text=settings.FishVoice;fishKey.Text=settings.FishKey;fishLocalVoice.Text=settings.FishLocalVoice;
        localUrl.Text=settings.LocalUrl; options.Text=settings.LocalOptions;
        cosyRoot.Text=settings.CosyVoiceRoot;
        startupCosy.Checked=settings.PrewarmCosyOnStartup;
        prewarmCosy.Checked=settings.PrewarmCosy;keepCosy.Checked=settings.KeepCosyReady;
        microphone.Checked=settings.UseMicrophone;
        asrUrl.Text=settings.AsrUrl; asrKey.Text=settings.AsrKey; asrModel.Text=settings.AsrModel;
        loginSwitch.Checked=store.Installed?DesktopStartup.Enabled:settings.StartAtLogin;
        pairingSwitch.Checked=settings.AutoPair;
        autoWebSwitch.Checked=settings.AutoWeb;
        memoryToolSwitch.Checked=settings.UseMemoryTools;
        recentLimit.Text=settings.RecentLimit.ToString();
        FillContacts();RefreshNotes();
        loading=false;dirty=false;
    }
    private Settings ReadSettings()
    {
        return new Settings {
            RecentLimit=ReadLimit(),
            Owner=store,Contacts=ReadContacts(),
            ChatUrl=chatUrl.Text.Trim(), ChatKey=chatKey.Text.Trim(), Model=modelName.Text.Trim(),
            ReasoningEffort=effort.SelectedIndex<0?"":levels[effort.SelectedIndex],
            Persona=persona.Text.Trim(), DialogueExamples=dialogueExamples.Text.Trim(), Captions=true, Mode=(OutputMode)mode.SelectedIndex,
            VoiceName=installed.SelectedItem as string ?? "", SpeechUrl=speechUrl.Text.Trim(),
            SpeechKey=speechKey.Text.Trim(), SpeechModel=speechModel.Text.Trim(), SpeechVoice=speechVoice.Text.Trim(),
            FishKey=fishKey.Text.Trim(),FishLocal=fishSource.SelectedIndex==1,FishServer=fishServer.Text.Trim(),
            FishVoice=fishVoice.Text.Trim(),FishLocalKey=fishLocalKey.Text.Trim(),FishLocalVoice=fishLocalVoice.Text.Trim(),
            LocalUrl=localUrl.Text.Trim(), LocalOptions=options.Text.Trim(), UseMicrophone=microphone.Checked,
            CosyVoiceRoot=cosyRoot.Text.Trim(),
            PrewarmCosyOnStartup=startupCosy.Checked,PrewarmCosy=prewarmCosy.Checked,KeepCosyReady=keepCosy.Checked,
            UseMemoryTools=memoryToolSwitch.Checked,
            AutoPair=pairingSwitch.Checked,AutoWeb=autoWebSwitch.Checked,StartAtLogin=loginSwitch.Checked,WallpaperExe=settings.WallpaperExe,
            AsrUrl=asrUrl.Text.Trim(), AsrKey=asrKey.Text.Trim(), AsrModel=asrModel.Text.Trim()
        };
    }
    private void SaveSettings()
    {
        StopPreview();
        try {
            var next=ReadSettings();
            next.Validate();
            foreach(var person in next.Contacts) {
                if(!person.Live || person.Voice=="text")continue;
                person.Profile(next).ValidateSpeech();
            }
            bool relink=settings.AutoPair!=next.AutoPair;
            bool profileChange=MemoryBook.Profile(settings)!=MemoryBook.Profile(next);
            bool limitChange=next.RecentLimit!=settings.RecentLimit;
            if(notesBox.Text!=loadedNotes && notesBox.Text!=book.Notes && profileChange)throw new UserError("请分别保存当前记忆和新的模型设置。");
            if(next.AutoPair && store.Installed) {
                next.WallpaperExe=DesktopStartup.FindEngine(next.WallpaperExe);
                if(next.WallpaperExe=="")throw new UserError("请先打开 Wallpaper Engine，再启用自动配对。");
            }
            bool originalLogin=store.Installed && DesktopStartup.Enabled;
            bool changeLogin=store.Installed && originalLogin!=next.StartAtLogin;
            if(changeLogin)DesktopStartup.SetLogin(next.StartAtLogin);
            try{
                if(notesBox.Text!=loadedNotes && notesBox.Text!=book.Notes)book.SaveNotes(notesBox.Text);
                store.Save(next);
            }catch{if(changeLogin)DesktopStartup.SetLogin(originalLogin);throw;}
            if(limitChange || callProfile!=null || serializer.Serialize(settings.Contacts)!=serializer.Serialize(next.Contacts) ||
            settings.ChatUrl!=next.ChatUrl || settings.ChatKey!=next.ChatKey ||
            settings.Model!=next.Model || settings.Persona!=next.Persona || settings.Examples!=next.Examples)NewContext();
            else CancelAll();
            if(next.Mode!=OutputMode.CosyVoice3 || next.CosyVoiceRoot!=settings.CosyVoiceRoot ||
               (!next.PrewarmCosyOnStartup && settings.PrewarmCosyOnStartup) ||
               (!next.PrewarmCosy && settings.PrewarmCosy) || (!next.KeepCosyReady && settings.KeepCosyReady))
                CosyVoice.Stop();
            StopPreparingVoices();
            foreach(var former in settings.Contacts){
                var current=Array.Find(next.Contacts,c=>c.Id==former.Id);
                if(current==null || !current.LocalVoice ||
                    (former.LocalVoice && CallerVoice.Key(former)!=CallerVoice.Key(current) && CallerVoice.Read(store,current)==null)){
                    try{CallerVoice.Remove(store,former);}catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
                }
            }
            settings=next;
            SavePreviewVoices(next);
            if(profileChange || limitChange)book=new MemoryBook(store,settings);
            if(profileChange)ShowUsage(null);
            recentLimit.Text=settings.RecentLimit.ToString();
            RefreshNotes();
            if(relink)PlanLink(false);
            modelName.Text=next.Model;
            dirty=false;
            SetStatus("设置已保存");
            PrepareLocalVoices(next);
        } catch (UserError error) { SetStatus(error.Message,true); }
        catch(Exception) { SetStatus("保存失败，请检查当前用户的目录权限",true); }
    }
    private void ResetSettings()
    {
        StopPreview();
        if(MessageBox.Show(this,"确定清除服务设置、全部对话记忆、永久配对与登录启动项吗？","清除本机配置",
            MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
        try {
            if(store.Installed && DesktopStartup.Enabled)DesktopStartup.SetLogin(false);
            StopPreparingVoices();CancelAll();CallerVoice.ClearAll(store);
            ClearDaily();MemoryBook.ForgetProfiles(store);store.Forget();Pair();
        }
        catch(Exception) { SetStatus("无法清除本机设置",true);return; }
        ResetWeb();CosyVoice.Stop();settings=new Settings();book=new MemoryBook(store,settings);ShowUsage(null);
        FillSettings(); SetStatus("已清除本机配置");
    }
}
