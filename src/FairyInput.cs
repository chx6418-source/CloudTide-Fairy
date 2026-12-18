using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed partial class FairyInput : Form
{
    private const int FullWidth=738, FullHeight=548, RailWidth=158, FoldedWidth=66, PageTop=76;
    private readonly Picture side=new Picture();
    private readonly Tool fold=new Tool();
    private readonly Label group=new Label(),heading=new Label();
    private readonly Tool hide=new Tool(),close=new Tool();
    private readonly Picture indicator=new Picture();
    private readonly Tool[] tabs=new Tool[7];
    private readonly Tool copy=new Tool();
    private bool folded;
    private DateTime pairUntil;
    private static readonly string[] headings={"壁纸配对","模型设置","语音朗读","语音输入","对话记忆","常规设置","通讯录"};
    private readonly InputEndpoint endpoint;
    private readonly NotifyIcon tray;
    private readonly Panel setup = new Panel(), model = new Panel(), voice = new Panel(), input = new Panel();
    private readonly Panel[] pages;
    private readonly TextBox pairing = new TextBox();
    private readonly Label status = new Label(), lifetime = new Label();
    private readonly Timer timer = new Timer { Interval = 250 };
    private readonly SettingsStore store;
    private Settings settings;
    private bool linked;
    private int page = -1;

    private bool startHidden;
    private bool serviceReady;
    private int retryTicks, retryDelay=1;
    private const string WaitingForPort="本机端口暂不可用，正在重试";
    internal bool StartHidden {
        set {
            startHidden=value;
            // Application.Run shows its main form once. Make that first frame
            // invisible without giving Windows a minimized restore rectangle.
            if(value){ShowInTaskbar=false;Opacity=0;}
        }
    }
    internal void Reveal(){PostUI(()=>OpenPage(0));}

    internal FairyInput() : this(new SettingsStore(SettingsStore.Root)) { }
    internal FairyInput(SettingsStore config) : this(config,null) { }
    private readonly System.Net.Http.HttpClient chatTransport;
    internal FairyInput(SettingsStore config,System.Net.Http.HttpClient transport)
    {
        chatTransport=transport;
        store = config;
        RestoreGain();SetupDaily();
        Text = "Fairy 服务设置";
        Font = UiFont(10);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = ShowIcon = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = dark;
        ForeColor = ink;
        KeyPreview = DoubleBuffered = true;
        ClientSize=new Size(FullWidth,FullHeight);
        Icon=Icon.ExtractAssociatedIcon(typeof(FairyInput).Assembly.Location);
        BuildShell();
        pages=new[]{setup,model,voice,input,memoryPage,commonPage,phonePage};
        foreach(var panel in pages) {
            panel.SetBounds(RailWidth+26,PageTop,528,panel==setup ? 450 : 376);
            panel.Visible=false;
            Controls.Add(panel);
        }
        bool failed = false;
        try { settings = store.Load(); }
        catch (Exception) { settings = new Settings(); failed=true; }
        endpoint=new InputEndpoint(cmd=>{
            if(IsDisposed || !IsHandleCreated)return null;
            return (string)Invoke(new Func<WallCommand,string>(ProcessWeb),cmd);
        });
        book=new MemoryBook(store,settings);
        BuildSettings();BuildPersonal();BuildPhonePage();
        BuildPairing();
        FillSettings();
        LoadPairing();
        SelectPage(0);
        if (failed) SetStatus("原设置无法读取，保存前仍会保留原文件",true);
        tray = new NotifyIcon { Text=Text, Icon=Icon, ContextMenuStrip=new ContextMenuStrip {
            Renderer=new TrayStyle(),BackColor=dark,ForeColor=ink,Font=UiFont(10),ShowImageMargin=true
        } };
        tray.ContextMenuStrip.Items.Add("模型设置", null, (s,e) => OpenPage(1));
        tray.ContextMenuStrip.Items.Add("壁纸配对", null, (s,e) => OpenPage(0));
        tray.ContextMenuStrip.Items.Add("记忆与状态中心", null, (s,e) => OpenLibrary());
            tray.ContextMenuStrip.Items.Add("停止生成和朗读", null, (s,e) => CancelAll());
        tray.ContextMenuStrip.Items.Add(new ToolStripSeparator());
        tray.ContextMenuStrip.Items.Add("退出扩展", null, (s,e) => Application.Exit());
        foreach(ToolStripItem item in tray.ContextMenuStrip.Items)
            if(item is ToolStripMenuItem)item.Padding=new Padding(5,6,12,6);
        tray.DoubleClick += (s,e) => OpenPage(0);
        KeyDown += (s,e) => {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Hide(); }
        };
        Shown += (s,e) => {
            tray.Visible=true;
            if(startHidden){Hide();Opacity=1;}else if(!linked)copy.Focus();
            StartService();
            if(startHidden && settings.PrewarmCosyOnStartup)CosyVoice.Prepare(settings);
            timer.Start();
        };
        VisibleChanged += (s,e) => { if (!Visible) StopPreview(); };

        SystemEvents.SessionSwitch+=SessionChanged;
        SystemEvents.PowerModeChanged+=PowerChanged;
        timer.Tick += (s,e) => {
            if (endpoint.Expired && copy.Enabled) {
                linked = false; pairing.Clear(); copy.Enabled = false;
                lifetime.Text = "配对码已过期";lifetime.ForeColor=warning;
                copy.Text="复制配对码";copy.Symbol=Mark.Copy;
                if (page==0) SetStatus("需要重新配对",true);
            }
            if(page==0 && !linked && copy.Enabled) UpdateCountdown();
            if(!serviceReady && --retryTicks<=0)StartService();
            if(serviceReady){CheckLink();TickWeb();}
        };
        Locate();
    }
    private void StartService()
    {
        // The form's 250 ms timer owns retries. No sleeps on the UI thread,
        // no extra startup registrations, and no pairing push before bind.
        if(!endpoint.Start()){
            retryTicks=retryDelay;
            retryDelay=Math.Min(32,retryDelay*2);
            tray.Text="Fairy · "+WaitingForPort;
            if(page==0)SetStatus(WaitingForPort,true);
            return;
        }
        serviceReady=true;
        tray.Text=Text;
        if(page==0 && status.Text==WaitingForPort)ShowPairStatus();
        PlanLink(startHidden);
    }
    private void ShowPairStatus()
    {
        if(!serviceReady && retryTicks>0)SetStatus(WaitingForPort,true);
        else SetStatus(linked?LinkStatus:blocked?"已暂停配对":endpoint.Expired?"需要重新配对":"等待连接",endpoint.Expired);
    }
    private void SessionChanged(object sender,SessionSwitchEventArgs e)
    {
        if(e.Reason==SessionSwitchReason.SessionLock || e.Reason==SessionSwitchReason.SessionLogoff ||
            e.Reason==SessionSwitchReason.RemoteDisconnect || e.Reason==SessionSwitchReason.ConsoleDisconnect)
            PostUI(()=>{ CancelAll(); Hide(); });
    }
    private void PowerChanged(object sender,PowerModeChangedEventArgs e)
    {
        if(e.Mode==PowerModes.Suspend) PostUI(()=>{ CancelAll(); Hide(); });
    }
    private void BuildShell()
    {
        side.BackColor=rail;
        side.SetBounds(1,1,RailWidth-1,Height-2);
        Controls.Add(side);
        side.Paint+=(s,e)=>{
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Glow(g,34,36,64,61,Color.FromArgb(45,26,137,234));
            DrawEye(g,folded?32:35,37,37);
            if(!folded) Caption(g,"Fairy",new Font("Segoe UI",19,FontStyle.Bold),ink,new Rectangle(60,14,92,42));
            using(var line=new Pen(RGB(0x1e2d3c))) {
                g.DrawLine(line,16,155,side.Width-16,155);
                g.DrawLine(line,16,482,side.Width-16,482);
            }
        };
        group.Text="服务设置";group.Font=UiFont(9);group.ForeColor=hint;
        group.SetBounds(23,172,115,23);side.Controls.Add(group);
        var titles=new[]{"壁纸配对","模型","朗读","语音输入","记忆","常规","通讯录"};
        var marks=new[]{Mark.Screen,Mark.Model,Mark.Voice,Mark.Mic,Mark.Chat,Mark.Clock,Mark.Phone};
        var rows=new[]{85,198,245,292,339,386,433};
        for(int i=0;i<tabs.Length;i++) {
            int n=i;
            tabs[i]=ActionAt(side,titles[i],marks[i],Style.Nav,11,rows[i],135,43);
            tabs[i].AccessibleName=headings[i];tips.SetToolTip(tabs[i],headings[i]);
            tabs[i].Click+=(s,e)=>SelectPage(n);
        }
        ActionAt(side,"收起侧栏",Mark.Collapse,Style.Ghost,12,494,133,39,fold);
        fold.AccessibleName="收起侧栏";
        fold.Click+=(s,e)=>Fold();
        heading.SetBounds(RailWidth+24,13,153,45);heading.Font=UiFont(15,true);
        heading.TextAlign=ContentAlignment.MiddleLeft; Controls.Add(heading);
        status.Font=UiFont(9.2f);status.TextAlign=ContentAlignment.MiddleRight;
        status.AutoEllipsis=true;status.UseMnemonic=false;Controls.Add(status);
        indicator.Size=new Size(12,12);Controls.Add(indicator);
        indicator.Paint+=(s,e)=>{
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            Dot(e.Graphics,Color.FromArgb(46,status.ForeColor),6,6,5.5f);
            Dot(e.Graphics,status.ForeColor,6,6,3);
        };
        ActionAt(this,"",Mark.Minimize,Style.Window,FullWidth-84,18,32,32,hide);
        ActionAt(this,"",Mark.Close,Style.Window,FullWidth-48,18,32,32,close);
        hide.AccessibleName="收起到托盘";tips.SetToolTip(hide,hide.AccessibleName);
        hide.Click+=(s,e)=>Hide(); close.Click+=(s,e)=>Close();
        MakeDraggable(side);MakeDraggable(this);MakeDraggable(heading);MakeDraggable(status);
    }
    private void Fold()
    {
        SuspendLayout();
        folded=!folded;
        int w=folded?FoldedWidth:RailWidth;
        int oldRight=Right;
        int newWidth=FullWidth-RailWidth+w;
        var workArea=Screen.FromControl(this).WorkingArea;
        SetBounds(Math.Max(workArea.Left,oldRight-newWidth),Top,newWidth,Height);
        side.Width=w-1;side.Invalidate();group.Visible=!folded;
        foreach(var tab in tabs) {
            tab.Small=folded;tab.Left=folded?10:11;tab.Width=folded?44:135;
            tab.Invalidate();
        }
        fold.Small=folded;fold.Symbol=folded?Mark.Expand:Mark.Collapse;
        fold.Width=folded?42:133;fold.AccessibleName=folded?"展开侧栏":"收起侧栏";
        tips.SetToolTip(fold,fold.AccessibleName);
        heading.Left=w+24;hide.Left=Width-84;close.Left=Width-48;
        foreach(var p in pages)p.Left=w+26;
        bar.Left=w+26;
        PlaceStatus();
        ResumeLayout(true);Invalidate(true);
    }
    private void BuildPairing()
    {
        var photo=new Picture();photo.SetBounds(0,0,528,143);
        photo.Paint+=(s,e)=>Banner(e);setup.Controls.Add(photo);
        LabelAt(setup,"首次配对码",0,160,110,25,10.5f,ink,true);
        lifetime.SetBounds(112,161,275,24);lifetime.Font=UiFont(9.2f);
        lifetime.TextAlign=ContentAlignment.MiddleLeft;setup.Controls.Add(lifetime);
        ActionAt(setup,"重新配对",Mark.Refresh,Style.Ghost,421,155,107,34).Click+=(s,e)=>BeginPairing();
        pairing.Font=new Font("Consolas",12);
        pairing.ReadOnly=true;
        FieldAt(setup,pairing,"配对码",0,195,378,43,"",true);
        ActionAt(setup,"复制配对码",Mark.Copy,Style.Main,389,195,139,43,copy);
        Numbered(setup,1,261,"在 Wallpaper Engine 中选择这张壁纸","把配对码粘贴到「Fairy 输入扩展 · 本次配对码」并保存。");
        Numbered(setup,2,323,"双击工作台上的键盘或鼠标","在键盘处输入，按 Enter 发送。回复显示在中央屏幕下方。");
        setup.Paint+=(s,e)=>Rule(e.Graphics,393);
        LabelAt(setup,"配对完成后永久有效。收起后服务继续运行。",0,407,377,42,9.5f,muted);
        BuildLinkedPanel();
        ActionAt(setup,"收起到托盘",Mark.Minimize,Style.Outline,389,407,139,41).Click+=(s,e)=>Hide();
        copy.Click+=(s,e)=>{
            if(endpoint.Expired){BeginPairing();if(!copy.Enabled)return;}
            try { Clipboard.SetText(pairing.Text);copy.Text="已复制";copy.Symbol=Mark.Check; }
            catch(System.Runtime.InteropServices.ExternalException) {
                pairing.UseSystemPasswordChar=false;pairing.Focus();pairing.SelectAll();copy.Text="请手动复制";
            }
        };
    }
    private void UpdateCountdown()
    {
        if(pairUntil==DateTime.MaxValue){lifetime.ForeColor=mint;lifetime.Text="已就绪，双击壁纸键盘";return;}
        int seconds=(int)Math.Ceiling((pairUntil-DateTime.UtcNow).TotalSeconds);
        var time=TimeSpan.FromSeconds(Math.Max(0,seconds));
        lifetime.ForeColor=seconds>45 ? muted : warning;
        lifetime.Text="剩余 "+time.ToString(time.TotalHours>=1?@"hh\:mm\:ss":@"mm\:ss");
    }
    private void Pair()
    {
        System.IO.File.Delete(PairFile);
        ResetWeb();
        linked=remembered=blocked=openedThisRun=false;
        ShowLinkState();
        pairing.UseSystemPasswordChar=true;
        foreach(Control c in pairing.Parent.Controls) {
            var reveal=c as Tool;
            if(reveal!=null) {reveal.Symbol=Mark.Eye;reveal.Invalidate();}
        }
        pairing.Text=endpoint.NewPairing();
        pairUntil=DateTime.UtcNow.AddMinutes(5);
        copy.Text="复制配对码";copy.Symbol=Mark.Copy;copy.Enabled=true;UpdateCountdown();
        SetStatus("等待连接");
    }
    private void SelectPage(int index)
    {
        if(page==index)return;
        if(page>=0)StopPreview();
        SuspendLayout();
        page=index;
        heading.Text=headings[index];
        close.AccessibleName="收起到托盘";
        tips.SetToolTip(close,close.AccessibleName);
        for(int i=0;i<pages.Length;i++) {
            pages[i].Visible=i==index;
            tabs[i].Active=i==index;tabs[i].Invalidate();
        }
        bar.Visible=index>0;
        if(index==0)ShowPairStatus();
        else SetStatus(dirty?"设置尚未保存":"仅保存在本机",dirty);
        if(index==0 && !linked && copy.Enabled)UpdateCountdown();
        ResumeLayout();
    }
    private void OpenPage(int index)
    {
        bool restore=!Visible || WindowState!=FormWindowState.Normal;
        SelectPage(index);
        ShowInTaskbar=true;
        // Changing taskbar visibility can recreate the native window. Restore
        // after Show so it cannot overwrite our position with minimized bounds.
        if(!Visible)Show();
        if(WindowState!=FormWindowState.Normal)WindowState=FormWindowState.Normal;
        int width=folded?FullWidth-RailWidth+FoldedWidth:FullWidth;
        var expected=new Size(width,FullHeight);
        if(ClientSize!=expected){ClientSize=expected;restore=true;}
        if(restore || !Screen.FromControl(this).WorkingArea.Contains(Bounds))Locate();
        BringToFront();Activate();
    }
    private void PostUI(Action action)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(action); } catch (InvalidOperationException) { }
    }
    private void SetStatus(string text,bool error=false)
    {
        status.Text=text;
        status.ForeColor=error ? warning : text.Contains("已") ? mint : text.StartsWith("正在") ? accent : muted;
        PlaceStatus();
    }
    private void PlaceStatus()
    {
        int w=Math.Min(300,TextRenderer.MeasureText(status.Text,status.Font).Width+4);
        status.SetBounds(Width-108-w,19,w,31);
        indicator.Location=new Point(status.Left-16,29);
        indicator.Invalidate();
        tips.SetToolTip(status,status.Text);
    }
    private void Locate()
    {
        var bounds=Screen.FromPoint(Cursor.Position).WorkingArea;
        int x=bounds.Left+(bounds.Width-Width)/2;
        int y=bounds.Top+(bounds.Height-Height)/2;
        Location = new Point(Math.Max(bounds.Left,x),Math.Max(bounds.Top,y));
    }
    private void MakeDraggable(Control area)
    {
        Point start = Point.Empty;
        area.MouseDown += (s,e) => { if (e.Button == MouseButtons.Left) start = PointToClient(Cursor.Position); };
        area.MouseMove += (s,e) => {
            if (area.Capture && e.Button == MouseButtons.Left)
                Location = new Point(Cursor.Position.X-start.X, Cursor.Position.Y-start.Y);
        };
    }
    protected override CreateParams CreateParams
    {
        get { var cp=base.CreateParams;cp.ClassStyle|=0x20000;return cp; }
    }
    private static void Rule(Graphics g,int y)
    {
        using(var pen=new Pen(edge))g.DrawLine(pen,0,y,527,y);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using(var border=new Pen(edge)) {
            var g=e.Graphics;
            g.DrawRectangle(border,0,0,Width-1,Height-1);
            g.DrawLine(border,side.Right,0,side.Right,Height-1);
            g.DrawLine(border,Width-97,23,Width-97,46);
        }
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason==CloseReason.UserClosing && tray.Visible) { e.Cancel=true; Hide(); return; }
        CancelAll();
        base.OnFormClosing(e);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) {
                StopPreparingVoices();
            SystemEvents.SessionSwitch-=SessionChanged;
            SystemEvents.PowerModeChanged-=PowerChanged;
            EndDaily();timer.Dispose();
            if(ime!=null)ime.Dispose();
            tips.Dispose();eye.Dispose();desk.Dispose();
            endpoint.Dispose();
            tray.Visible=false; tray.ContextMenuStrip.Dispose(); tray.Dispose();
        }
        base.Dispose(disposing);
    }
}
