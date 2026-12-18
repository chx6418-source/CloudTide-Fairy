using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class FairyInput
{
    private readonly Panel phonePage=new Panel(),identityPage=new Panel(),soundPage=new Panel(),
        rolePage=new Panel(),samplesPage=new Panel();
    private readonly TextBox personExamples=new TextBox();
    private readonly Selector personChoice=new Selector();
    private Label choiceTitle,choiceHint;
    private Tool roleTab,samplesTab,resetRole,resetSamples,resetGreeting;
    private readonly Panel refPage=new Panel(),voiceIdPage=new Panel(),textOnlyPage=new Panel();
    private readonly Selector contactList=new Selector(),contactSound=new Selector();
    private readonly TextBox personName=new TextBox(),personAliases=new TextBox(),personGreeting=new TextBox(),
        personPersona=new TextBox(),personWave=new TextBox(),personTranscript=new TextBox(),personVoiceId=new TextBox();
    private readonly List<PhoneContact> entries=new List<PhoneContact>();
    private readonly Panel originalsPage=new Panel();
    private readonly CheckBox liveCall=new Switch();
    private readonly Selector originals=new Selector();
    private Tool addPerson,dropPerson,phonePreview,identityTab,soundTab,originalTab,previewOriginal,dropOriginal;
    private Label noOriginals;
    private bool fillingPerson;
    private int selectedPerson=-1;
    private static readonly string[] sounds={"text","cosy","api","auto","fish-cloud","fish-local"};

    private void BuildPhonePage()
    {
        contactList.AccessibleName="通话联系人";
        contactList.SetBounds(0,0,214,41);phonePage.Controls.Add(contactList);
        addPerson=ActionAt(phonePage,"新增角色",Mark.None,Style.Outline,224,0,96,40);
        dropPerson=ActionAt(phonePage,"",Mark.Trash,Style.Ghost,324,0,38,40);
        dropPerson.AccessibleName="移除联系人";tips.SetToolTip(dropPerson,"移除自定义联系人");
        CheckAt(phonePage,liveCall,"实时通话",4);liveCall.SetBounds(383,4,145,32);
        tips.SetToolTip(liveCall,"只为当前联系人开启模型对话，关闭后播放原声。");
        var strip=new Card{BackColor=field,FillColor=field,Stroke=edge};
        strip.SetBounds(0,53,528,44);phonePage.Controls.Add(strip);
        originalTab=ActionAt(strip,"原声",Mark.None,Style.Chip,4,4,78,36);
        identityTab=ActionAt(strip,"角色资料",Mark.None,Style.Chip,83,4,107,36);
        roleTab=ActionAt(strip,"通话人设",Mark.None,Style.Chip,191,4,110,36);
        samplesTab=ActionAt(strip,"对话示例",Mark.None,Style.Chip,302,4,110,36);
        soundTab=ActionAt(strip,"通话声音",Mark.None,Style.Chip,413,4,111,36);
        foreach(var panel in new[]{identityPage,soundPage,originalsPage,rolePage,samplesPage}){
            panel.SetBounds(0,108,528,268);phonePage.Controls.Add(panel);
        }
        originalTab.Click+=(s,e)=>PhoneTab(originalsPage);
        identityTab.Click+=(s,e)=>PhoneTab(identityPage);
        roleTab.Click+=(s,e)=>PhoneTab(rolePage);
        samplesTab.Click+=(s,e)=>PhoneTab(samplesPage);
        soundTab.Click+=(s,e)=>{PhoneTab(soundPage);ShowVoiceDetails();};
        liveCall.CheckedChanged+=(s,e)=>{
            if(fillingPerson)return;
            PhoneTab(liveCall.Checked?identityPage:originalsPage);Changed(s,e);
        };
        BuildOriginals();
        Entry(identityPage,"角色名称",personName,0,0,182,"例如 小满");
        Entry(identityPage,"拨号别名",personAliases,194,0,334,"多个叫法用顿号分隔");
        LabelAt(identityPage,"实时通话接听语",0,79,362,22,10,ink,true);
        personGreeting.Font=UiFont(10.5f);
        FieldAt(identityPage,personGreeting,"实时通话接听语",0,108,528,41,"接通时说的第一句话");
        resetGreeting=ActionAt(identityPage,"恢复默认",Mark.Undo,Style.Ghost,416,75,112,31);
        resetGreeting.AccessibleName="恢复当前角色的接听语";
        resetGreeting.Click+=(s,e)=>{
            if(selectedPerson<0)return;
            var person=entries[selectedPerson];
            var preset=CallScript.Get(person.Id,person.RoleChoice);
            if(preset!=null)SetPersonText(personGreeting,preset.Greeting);
        };
        personName.MaxLength=20;personAliases.MaxLength=128;personGreeting.MaxLength=120;
        choiceTitle=LabelAt(identityPage,"",0,162,528,22,10,ink,true);
        personChoice.SetBounds(0,191,528,41);identityPage.Controls.Add(personChoice);
        choiceHint=LabelAt(identityPage,"",0,239,528,26,9.2f,muted);
        personChoice.SelectedIndexChanged+=(s,e)=>ChangePersonRole();
        resetRole=BuildPersonEditor(rolePage,personPersona,false);
        resetSamples=BuildPersonEditor(samplesPage,personExamples,true);
        contactSound.AccessibleName="角色音色来源";
        contactSound.Items.AddRange(new[]{"仅文字","本机 CosyVoice3  ·  指定参考音","兼容 API  ·  角色音色 ID","本机自动  ·  从原声选取",
            "Fish Audio S2 Pro  ·  官方云端","Fish Audio S2 Pro  ·  本机服务"});
        contactSound.SetBounds(0,1,384,40);soundPage.Controls.Add(contactSound);
        phonePreview=ActionAt(soundPage,"试听",Mark.Play,Style.Outline,397,1,131,40);
        foreach(var panel in new[]{refPage,voiceIdPage,textOnlyPage,autoVoicePage,personFishCloud,personFishLocal}){
            panel.SetBounds(0,51,528,217);soundPage.Controls.Add(panel);
        }
        Entry(refPage,"本机参考音",personWave,0,0,400,"选择你有权使用的单人 WAV");
        personWave.MaxLength=1024;
        ActionAt(refPage,"选择文件",Mark.None,Style.Outline,410,29,118,40).Click+=(s,e)=>{
            using(var pick=new OpenFileDialog{Title="选择本机参考音",Filter="WAV 音频|*.wav",CheckFileExists=true,RestoreDirectory=true}){
                if(pick.ShowDialog(this)==DialogResult.OK)personWave.Text=pick.FileName;
            }
        };
        LabelAt(refPage,"参考音台词   ·   可留空",0,80,408,23,10,ink,true);
        MultiEntry(refPage,personTranscript,"参考音里的原话",108,68,1000,"留空由本机自动选段和识别。手填时请对应整段 WAV。");
        BuildCallerAudio();
        BuildFishCaller();
        LabelAt(textOnlyPage,"接听后使用字幕",0,20,510,34,12,ink,true);
        Help(textOnlyPage,"未配置音色时，角色只回复文字。你仍可使用键盘或语音输入。",65);
        Help(textOnlyPage,"在壁纸上双击键盘，点击听筒，或输入「帮我打电话给叶瞬光」。",101);

        contactList.SelectedIndexChanged+=(s,e)=>{
            if(fillingPerson)return;
            bool keepSamples=samplesTab.Active,keepRole=roleTab.Active;
            CapturePerson();LoadPerson(contactList.SelectedIndex);
            if(keepSamples)PhoneTab(samplesPage);
            if(keepRole)PhoneTab(rolePage);
        };
        contactSound.SelectedIndexChanged+=(s,e)=>{
            if(!fillingPerson){StopPreview();Changed(s,e);}
            ShowSound();
            if(!fillingPerson)ShowVoiceDetails();
        };
        foreach(var box in new[]{personName,personAliases,personGreeting,personPersona,personExamples,personVoiceId,personWave,personTranscript,
            personFishVoice,personFishLocalVoice})
            box.TextChanged+=(s,e)=>{
                if(fillingPerson)return;
                if(box==personName && selectedPerson>=0){
                    entries[selectedPerson].Name=personName.Text.Trim();
                    contactList.Invalidate();
                }
                Changed(s,e);
            };
        addPerson.Click+=(s,e)=>{
            if(entries.Count(c=>!c.BuiltIn)>=PhoneContact.MaxCustom){SetStatus("已达到 32 位自定义角色上限",true);return;}
            CapturePerson();entries.Add(PhoneContact.Create());
            RefreshContacts(entries.Count-1);PhoneTab(identityPage);personName.Focus();Changed(s,e);
        };
        dropPerson.Click+=(s,e)=>{
            if(selectedPerson<0||entries[selectedPerson].BuiltIn)return;
            if(MessageBox.Show(this,"从通讯录移除这个角色？保存前可以撤销。原始录音和加密记忆文件会保留，重建同名角色不会继承记忆。",
                "移除联系人",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            entries.RemoveAt(selectedPerson);RefreshContacts(Math.Min(selectedPerson,entries.Count-1));Changed(s,e);
        };
        phonePreview.Click+=(s,e)=>PreviewPerson();
        PhoneTab(originalsPage);
    }
    private void BuildOriginals()
    {
        LabelAt(originalsPage,"游戏原声",0,0,176,28,11,ink,true);
        Help(originalsPage,"关闭实时通话时，每次接通按顺序播放一段，播完自动挂断。",32);
        originals.AccessibleName="原声播放顺序";originals.SetBounds(0,74,398,41);
        originalsPage.Controls.Add(originals);
        noOriginals=LabelAt(originalsPage,"还没有录音",0,75,386,38,10,muted);
        ActionAt(originalsPage,"导入原声",Mark.None,Style.Outline,410,74,118,40).Click+=(s,e)=>{
            using(var picker=new OpenFileDialog{Title="导入游戏原声（可以多选）",Multiselect=true,
                Filter="16 位 PCM WAV|*.wav",CheckFileExists=true,RestoreDirectory=true}){
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                try{AddRecordings(picker.FileNames);}
                catch(UserError ex){SetStatus(ex.Message,true);}
            }
        };
        previewOriginal=ActionAt(originalsPage,"试听原声",Mark.Play,Style.Outline,0,130,132,38);
        previewOriginal.Click+=(s,e)=>ListenOriginal();
        dropOriginal=ActionAt(originalsPage,"从列表移除",Mark.Trash,Style.Ghost,148,130,147,38);
        dropOriginal.Click+=(s,e)=>{
            int index=originals.SelectedIndex;if(index<0)return;
            var c=entries[selectedPerson];StopPreview();
            c.Recordings=c.Recordings.Where((file,i)=>i!=index).ToArray();
            RefreshRecordings(0);Changed(s,e);
        };
        useOriginal=ActionAt(originalsPage,"用原声开启实时通话",Mark.None,Style.Outline,310,130,218,38);
        useOriginal.Click+=(s,e)=>{
            if(selectedPerson<0 || entries[selectedPerson].Recordings.Length==0)return;
            liveCall.Checked=true;contactSound.SelectedIndex=3;
            PhoneTab(soundPage);ShowVoiceDetails();
        };
        Help(originalsPage,"可多选 16 位 PCM WAV，最多 24 段。仅保存本机路径，请保留文件。",185);
        Help(originalsPage,"默认只播放。选用原声合成后，CosyVoice3 会在本机自动选段、识别。",216);
    }
    private void AddRecordings(string[] files)
    {
        var c=entries[selectedPerson];
        var choices=c.Recordings.Concat(files).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(choices.Length>24)throw new UserError("每位联系人最多可导入 24 段原声。");
        foreach(string path in files)PhoneContact.Recording(path);
        int start=Math.Min(c.Recordings.Length,choices.Length-1);
        c.Recordings=choices;RefreshRecordings(start);Changed(originals,EventArgs.Empty);
    }
    private void RefreshRecordings(int index)
    {
        originals.Items.Clear();
        int n=0;
        foreach(string f in entries[selectedPerson].Recordings)
            originals.Items.Add((++n).ToString("00")+"   "+System.IO.Path.GetFileName(f));
        bool has=n>0;
        noOriginals.Visible=!has;
        originals.Visible=dropOriginal.Enabled=previewOriginal.Enabled=useOriginal.Enabled=has;
        if(has)originals.SelectedIndex=index;
    }
    private async void ListenOriginal()
    {
        if(previewRequest!=null){StopPreview();return;}
        if(Busy||originals.SelectedIndex<0){SetStatus("请先结束当前操作",true);return;}
        string file=entries[selectedPerson].Recordings[originals.SelectedIndex];
        var req=previewRequest=new System.Threading.CancellationTokenSource();
        previewOriginal.Text="停止试听";
        try{
            await System.Threading.Tasks.Task.Run(()=>Playback.Play(PhoneContact.Recording(file),req.Token,n=>{}),req.Token);
        }catch(Exception ex){if(previewRequest==req)SetStatus(Explain(ex),true);}
        finally{if(previewRequest==req)StopPreview();req.Dispose();}
    }
    private void MultiEntry(Panel parent,TextBox box,string name,int y,int h,int max,string cue)
    {
        box.Multiline=true;box.AcceptsReturn=true;box.ScrollBars=ScrollBars.None;
        box.MaxLength=max;box.Font=UiFont(10.4f);
        FieldAt(parent,box,name,0,y,528,h,cue);
    }
    private Tool BuildPersonEditor(Panel panel,TextBox box,bool samples)
    {
        string heading=samples?"对话示例":"人设与说话习惯";
        LabelAt(panel,samples?"用几组问答示范说话方式":heading,0,0,380,32,10.4f,ink,true);
        var reset=ActionAt(panel,"恢复默认",Mark.Undo,Style.Ghost,416,0,112,32);
        reset.AccessibleName="恢复当前角色的"+heading;
        reset.Click+=(s,e)=>{
            if(selectedPerson<0)return;
            var person=entries[selectedPerson];
            var preset=CallScript.Get(person.Id,person.RoleChoice);
            if(preset!=null)SetPersonText(box,samples?preset.Examples:preset.Persona);
        };
        MultiEntry(panel,box,heading,40,193,2048,samples?"每组写一句你的话和一句角色的回应，组与组之间空一行。":"身份、彼此的关系、习惯和说话的语气。");
        box.ScrollBars=ScrollBars.Vertical;
        LabelAt(panel,samples?"仅供当前角色参考，不计入记忆。清空并保存可停用。":
            "仅在这位联系人实时通话时发给对话模型。",0,239,528,26,9.2f,muted);
        return reset;
    }
    private static void SetPersonText(TextBox box,string value)
    {
        box.Text=value??"";box.SelectionStart=0;box.SelectionLength=0;box.ScrollToCaret();
    }
    private void FillPersonRole(PhoneContact person)
    {
        personChoice.Items.Clear();
        for(int i=0;;i++){
            var script=CallScript.Get(person.Id,i);
            if(script==null || script.Option=="")break;
            personChoice.Items.Add(script.Option);
        }
        bool options=personChoice.Items.Count>0;
        personChoice.Visible=options;
        if(options)personChoice.SelectedIndex=person.RoleChoice;
        choiceTitle.Text=!options?"通话设置":person.Id=="shunguang"?"师姐对你的称呼":"接听者";
        personChoice.AccessibleName=choiceTitle.Text;
        choiceHint.Top=options?239:190;
        choiceHint.Text=!options?"人设、对话示例和声音都可以单独设置。关闭实时通话时仅播放原声。":
            person.Id=="shunguang"?"随对话判断时，师姐会先用「你」。自定义接听语始终保留。":
            "三人独立保存原声、实时通话、音色、人设和记忆。";
        resetGreeting.Visible=resetRole.Visible=resetSamples.Visible=person.BuiltIn;
        SetPersonText(personGreeting,person.Greeting);
        SetPersonText(personPersona,person.Persona);
        SetPersonText(personExamples,person.DialogueExamples);
    }
    private void ChangePersonRole()
    {
        if(fillingPerson || selectedPerson<0 || personChoice.SelectedIndex<0)return;
        var person=entries[selectedPerson];
        if(person.RoleChoice==personChoice.SelectedIndex)return;
        StopPreview();CapturePerson();
        person.SelectRole(personChoice.SelectedIndex);
        if(person.Id=="sunbringer"){
            LoadPerson(selectedPerson);PhoneTab(identityPage);
            Changed(personChoice,EventArgs.Empty);return;
        }
        SetPersonText(personGreeting,person.Greeting);
        SetPersonText(personPersona,person.Persona);
        SetPersonText(personExamples,person.DialogueExamples);
        Changed(personChoice,EventArgs.Empty);
    }
    private void PhoneTab(Panel panel)
    {
        StopPreview();
        identityPage.Visible=identityTab.Active=panel==identityPage;
        soundPage.Visible=soundTab.Active=panel==soundPage;
        originalsPage.Visible=originalTab.Active=panel==originalsPage;
        rolePage.Visible=roleTab.Active=panel==rolePage;
        samplesPage.Visible=samplesTab.Active=panel==samplesPage;
        roleTab.Invalidate();samplesTab.Invalidate();
        identityTab.Invalidate();soundTab.Invalidate();originalTab.Invalidate();
    }
    private void ShowSound()
    {
        int n=contactSound.SelectedIndex;
        refPage.Visible=n==1;voiceIdPage.Visible=n==2;textOnlyPage.Visible=n==0;
        autoVoicePage.Visible=n==3;
        personFishCloud.Visible=n==4;personFishLocal.Visible=n==5;
        phonePreview.Enabled=n>0;
    }
    private void FillContacts()
    {
        previewVoices.Clear();
        entries.Clear();entries.AddRange(settings.Contacts.Select(e=>e.Copy()));
        RefreshContacts(Math.Max(0,Math.Min(selectedPerson,entries.Count-1)));
    }
    private void RefreshContacts(int index)
    {
        fillingPerson=true;
        contactList.Items.Clear();contactList.Items.AddRange(entries.ToArray());
        contactList.SelectedIndex=index;
        fillingPerson=false;
        LoadPerson(index);
    }
    private void LoadPerson(int index)
    {
        if(index<0||index>=entries.Count)return;
        StopPreview();selectedPerson=index;fillingPerson=true;
        var c=entries[index];
        liveCall.Checked=c.Live;
        RefreshRecordings(0);PhoneTab(c.Live?identityPage:originalsPage);
        personName.Text=c.Name;personAliases.Text=c.Aliases;
        FillPersonRole(c);personVoiceId.Text=c.VoiceId;
        personFishVoice.Text=c.FishVoice;personFishLocalVoice.Text=c.FishLocalVoice;
        personWave.Text=c.Wave;personTranscript.Text=c.Transcript;
        personName.ReadOnly=personAliases.ReadOnly=c.BuiltIn;
        dropPerson.Enabled=!c.BuiltIn;
        contactSound.SelectedIndex=Array.IndexOf(sounds,c.Voice);ShowSound();
        fillingPerson=false;
        ShowVoiceDetails();
    }
    private void CapturePerson()
    {
        if(selectedPerson<0)return;
        var c=entries[selectedPerson];
        c.Live=liveCall.Checked;
        c.Name=personName.Text.Trim();c.Aliases=personAliases.Text.Trim();
        c.Greeting=personGreeting.Text.Trim();c.Persona=personPersona.Text.Trim();
        c.DialogueExamples=personExamples.Text.Trim();
        c.Voice=sounds[contactSound.SelectedIndex];c.VoiceId=personVoiceId.Text.Trim();
        c.FishVoice=personFishVoice.Text.Trim();c.FishLocalVoice=personFishLocalVoice.Text.Trim();
        c.Wave=personWave.Text.Trim();c.Transcript=personTranscript.Text.Trim();
    }
    private PhoneContact[] ReadContacts()
    {
        CapturePerson();return entries.Select(c=>c.Copy()).ToArray();
    }
    private void PreviewPerson()
    {
        if(previewRequest!=null){StopPreview();SetStatus("试听已停止");return;}
        try{
            var profile=ReadSettings();
            var c=profile.Contacts[selectedPerson];
            if(c.Greeting=="" || c.Voice=="text")throw new UserError("请填写接听语和声音设置。");
            var caller=c.Profile(profile);
            if(c.LocalVoice){
                c.CheckReference(true);
                if(dirty){caller.PreparedVoice=SelectedVoice(c);caller.Owner=null;}
            }
            PreviewSpeech(caller,c.Greeting,phonePreview);
        }catch(UserError ex){SetStatus(ex.Message,true);}
    }
}
