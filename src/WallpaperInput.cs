using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

// Windows creates one default IME window per UI thread. On a 125% desktop
// the settings thread already owns a 96-DPI IME. Switching DPI just around
// CreateHandle leaves that IME at 96 even though the edit is at 120.
internal sealed class WallpaperEditor : IDisposable
{
    private readonly WallpaperInput view;
    private readonly System.Threading.Thread thread;
    private string pending;
    private bool submit,cancel;
    internal bool Editing {get;private set;}
    internal int Rows {get;private set;}
    internal int Length {get;private set;}

    internal WallpaperEditor()
    {
        var ready=new TaskCompletionSource<WallpaperInput>();
        thread=new System.Threading.Thread(()=>WallpaperInput.InScreenPixels(()=>{
            try{
                using(var input=new WallpaperInput()){
                    var hwnd=input.Handle;
                    input.BeginInvoke((Action)(()=>ready.TrySetResult(input)));
                    Application.Run();
                }
            }catch(Exception ex){ready.TrySetException(ex);}
        })){IsBackground=true,Name="Fairy wallpaper input"};
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        view=ready.Task.GetAwaiter().GetResult();
    }
    // Only the editor thread touches controls or the pending result. A poll
    // snapshots the result once. Never invoke the settings thread from here.
    internal void Begin(WallCommand command)
    {
        view.Invoke((Action)(()=>{
            if(pending==null)view.Begin(command,(text,enter,escape)=>{
                pending=text;submit=enter;cancel=escape;
            });
        }));
        Editing=true;
    }
    internal void Place(WallCommand command)
    {
        if(Editing)view.Invoke((Action)(()=>{if(view.Visible)view.Place(command);}));
    }
    internal void Commit()
    {
        if(Editing)view.Invoke((Action)(()=>view.Commit(false)));
    }
    internal void Poll(bool settingsFocused,Action<string,bool,bool> confirm)
    {
        if(!Editing)return;
        string text=null;bool enter=false,escape=false;
        view.Invoke((Action)(()=>{
            Editing=view.Visible;
            if(Editing){view.TrackFocus(settingsFocused);Rows=view.Rows;Length=view.Length;}
            text=pending;enter=submit;escape=cancel;pending=null;
        }));
        if(text!=null)confirm(text,enter,escape);
    }
    internal void Dismiss()
    {
        if(Editing && view.IsHandleCreated)view.Invoke((Action)(()=>{pending=null;view.Dismiss();}));
        Editing=false;
    }
    public void Dispose()
    {
        if(view.IsHandleCreated){
            try{view.BeginInvoke((Action)(()=>{view.Dismiss();Application.ExitThread();}));}
            catch(InvalidOperationException){ /* Application.Exit already ended this loop. */ }
        }
        thread.Join(1500);
    }
}

// Wallpaper Engine forwards desktop clicks but not character/IME messages.
// This is only the editable rectangle. No history, provider or send action here.
internal sealed class WallpaperInput : Form
{
    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    internal static void InScreenPixels(Action draw)
    {
        // Only the editor is overlaid on a physical-pixel web surface.
        // Keep the existing settings window and tray at their original scale.
        IntPtr previous=IntPtr.Zero;
        try {
            try {previous=SetThreadDpiAwarenessContext(new IntPtr(-4));} // Per-monitor v2
            catch(EntryPointNotFoundException){ /* Older Windows uses logical coordinates. */ }
            draw();
        } finally {
            if(previous!=IntPtr.Zero)SetThreadDpiAwarenessContext(previous);
        }
    }
    private sealed class Entry : TextBox
    {
        internal bool Composing;
        internal void Prepare(){if(!IsHandleCreated)CreateHandle();}
        internal int LinePixels;
        private bool placing;
        private const int ImeStart=0x010D,ImeEnd=0x010E,ImeUpdate=0x010F,ImeRequest=0x0288,ImeNotify=0x0282;
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int left,top,right,bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct ImePosition { internal uint size,offset; internal Point caret; internal int height; internal Rect edit; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Candidate { internal uint index,style; internal Point caret; internal Rect exclude; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Composition { internal uint style; internal Point caret; internal Rect bounds; }
        [DllImport("user32.dll")] private static extern bool GetCaretPos(out Point point);
        [DllImport("imm32.dll")] private static extern IntPtr ImmGetContext(IntPtr hwnd);
        [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(IntPtr hwnd,IntPtr context);
        [DllImport("imm32.dll")] private static extern bool ImmSetCandidateWindow(IntPtr context,ref Candidate candidate);
        [DllImport("imm32.dll")] private static extern bool ImmSetCompositionWindow(IntPtr context,ref Composition composition);

        // GetCaretPos includes visual wrapping, scrolling and an uncommitted
        // composition. Never borrow the caret of a different focused control.
        private Point CaretPoint()
        {
            Point point;
            if(!Focused || !GetCaretPos(out point) || !ClientRectangle.Contains(point))
                point=GetPositionFromCharIndex(SelectionStart);
            return new Point(Math.Max(0,Math.Min(point.X,ClientSize.Width-1)),
                Math.Max(0,Math.Min(point.Y,ClientSize.Height-1)));
        }
        // IMR_QUERYCHARPOSITION takes physical screen coordinates. The default
        // IME and legacy composition window APIs below need edit-client pixels.
        private bool SupplyPosition(IntPtr address)
        {
            if(address==IntPtr.Zero || Marshal.ReadInt32(address)<Marshal.SizeOf(typeof(ImePosition)))return false;
            var data=(ImePosition)Marshal.PtrToStructure(address,typeof(ImePosition));
            if(data.offset>Settings.MaxInput)return false;
            InScreenPixels(()=>{
                Point p=CaretPoint();
                if(data.offset>0 && data.offset<TextLength-SelectionStart)
                    p=GetPositionFromCharIndex(SelectionStart+(int)data.offset);
                data.caret=PointToScreen(p);
                data.height=Math.Max(1,LinePixels);
                var r=RectangleToScreen(ClientRectangle);
                data.edit=new Rect{left=r.Left,top=r.Top,right=r.Right,bottom=r.Bottom};
            });
            Marshal.StructureToPtr(data,address,false);
            return true;
        }
        internal void AnchorIme(bool candidateOnly=false)
        {
            if(placing || !IsHandleCreated || LinePixels<=0 || (!Focused && !Composing))return;
            placing=true;
            try{
                InScreenPixels(()=>{
                    IntPtr hwnd=Handle,context=ImmGetContext(hwnd);
                    if(context==IntPtr.Zero)return;
                    try{
                        Point p=CaretPoint();
                        var candidate=new Candidate{style=0x80,caret=p, // CFS_EXCLUDE
                            exclude=new Rect{left=0,top=p.Y,right=ClientSize.Width,bottom=p.Y+LinePixels+3}};
                        ImmSetCandidateWindow(context,ref candidate);
                        if(candidateOnly)return;
                        var composition=new Composition{style=2,caret=p}; // CFS_POINT
                        ImmSetCompositionWindow(context,ref composition);
                    }finally{ImmReleaseContext(hwnd,context);}
                });
            }finally{placing=false;}
        }
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc,IntPtr font);
        [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr dc,int mode);
        [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr dc,uint rgb);
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]
        private static extern bool GetTextExtentPoint32(IntPtr dc,string text,int count,out Size size);
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]
        private static extern bool TextOut(IntPtr dc,int x,int y,string text,int count);

        // A second Font -> HFONT conversion via TextRenderer can apply system
        // DPI a second time. Use the edit control's own glyphs and line height.
        internal int Line(Graphics g,bool paint)
        {
            const string hint="和 Fairy 说点什么…";
            var font=Message.Create(Handle,0x0031,IntPtr.Zero,IntPtr.Zero); // WM_GETFONT
            base.WndProc(ref font);
            IntPtr dc=g.GetHdc();
            IntPtr old=SelectObject(dc,font.Result);
            try {
                if(paint){
                    int mode=SetBkMode(dc,1);
                    uint color=SetTextColor(dc,0xbbb396);
                    TextOut(dc,Math.Max(3,SystemInformation.CaretWidth+2),0,hint,hint.Length);
                    SetTextColor(dc,color);SetBkMode(dc,mode);
                }
                Size size;
                return GetTextExtentPoint32(dc,hint,hint.Length,out size)?size.Height:Font.Height;
            } finally {SelectObject(dc,old);g.ReleaseHdc(dc);}
        }
        protected override void WndProc(ref Message message)
        {
            if(message.Msg==ImeRequest && message.WParam==(IntPtr)6 && SupplyPosition(message.LParam)){
                message.Result=(IntPtr)1;return;
            }
            if(message.Msg==ImeStart){Composing=true;Invalidate();}
            if(message.Msg==ImeEnd){Composing=false;Invalidate();}
            base.WndProc(ref message);
            const int Focus=0x0007,KeyUp=0x0101,CharInput=0x0102,MouseUp=0x0202,Language=0x0051,Paste=0x0302;
            if(message.Msg==ImeStart || message.Msg==ImeUpdate || message.Msg==Focus || message.Msg==Language ||
               (message.Msg==ImeNotify && message.WParam==(IntPtr)5))AnchorIme();
            else if(message.Msg==KeyUp || message.Msg==MouseUp || message.Msg==CharInput ||
                    message.Msg==ImeEnd || message.Msg==Paste)AnchorIme(true);
            const int Paint=0x000F,Print=0x0317;
            bool printing=message.Msg==Print && message.WParam!=IntPtr.Zero;
            if((message.Msg==Paint || printing) && !Composing && TextLength==0) {
                using(var g=printing?Graphics.FromHdc(message.WParam):CreateGraphics())
                    Line(g,true);
            }
        }
    }
    private readonly Entry entry=new Entry();
    private readonly Timer pendingBlur=new Timer();
    private bool hadForeground,ownerActive;
    private bool InForeground {get{return Visible && IsHandleCreated && GetForegroundWindow()==Handle;}}
    private Rectangle screen;
    private Font editorFont;
    private double fieldScale;
    private int lineHeight;
    internal int Rows {get{return Math.Max(1,Math.Min(6,entry.GetLineFromCharIndex(entry.TextLength)+1));}}
    internal int Length {get{return entry.TextLength;}}
    private Action<string,bool,bool> complete;
    internal WallpaperInput()
    {
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;ShowIcon=false;
        Text="Fairy · 壁纸输入";
        BackColor=Color.FromArgb(16,40,50);
        entry.AccessibleName="壁纸消息输入";
        entry.Multiline=true;entry.AcceptsReturn=true;entry.WordWrap=true;entry.MaxLength=Settings.MaxInput;
        entry.ImeMode=ImeMode.Inherit;entry.ForeColor=Color.FromArgb(229,245,255);
        entry.BackColor=BackColor;entry.BorderStyle=BorderStyle.None;
        entry.Dock=DockStyle.Fill;
        Controls.Add(entry);
        entry.KeyDown+=(s,e)=>{
            if(entry.Composing)return;
            if(e.KeyCode==Keys.Escape || (e.KeyCode==Keys.Enter && !e.Shift)) {
                e.SuppressKeyPress=true;
                Commit(e.KeyCode==Keys.Enter,e.KeyCode==Keys.Escape);
            }
        };
        // A popup can briefly deactivate the form before focus returns to the
        // same edit. Keep its selection, undo buffer and IME alive in between.
        Deactivate+=(s,e)=>DeferBlur();
        entry.LostFocus+=(s,e)=>DeferBlur();
        Activated+=(s,e)=>{
            pendingBlur.Stop();
            if(complete!=null && InForeground && !entry.Focused)entry.Focus();
        };
        entry.GotFocus+=(s,e)=>{if(InForeground)pendingBlur.Stop();};
        pendingBlur.Tick+=(s,e)=>{
            pendingBlur.Stop();
            if(complete==null)return;
            // Only repair child focus inside our already active window.
            // Never activate this form over another foreground application.
            if(!ownerActive && InForeground && (entry.Focused || entry.Focus()))return;
            Commit(false);
        };
        FormClosing+=(s,e)=>{
            if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Commit(false);}
        };
    }
    // Focus is per input queue. The editor can still own its thread's caret
    // after switching to settings, without ever receiving WM_KILLFOCUS.
    internal void TrackFocus(bool settingsFocused)
    {
        if(complete==null)return;
        ownerActive=settingsFocused;
        if(!ownerActive && InForeground){
            hadForeground=true;
            if(entry.Focused)pendingBlur.Stop();
        }else if(ownerActive || hadForeground)DeferBlur();
    }
    private void DeferBlur()
    {
        if(complete==null || pendingBlur.Enabled)return;
        pendingBlur.Interval=entry.Composing?1200:500;
        pendingBlur.Start();
    }
    internal void Begin(WallCommand c,Action<string,bool,bool> done)
    {
        pendingBlur.Stop();
        hadForeground=ownerActive=false;
        InScreenPixels(()=>{
            screen=Screen.FromPoint(Cursor.Position).Bounds;
            Arrange(c);
            entry.Text=(c.text??"").Replace("\r\n","\n").Replace("\n","\r\n");
            entry.SelectionStart=entry.TextLength;
            complete=done;
            // Windows may deliver the first activation asynchronously. Only
            // an actual Deactivate/LostFocus starts the blur countdown.
            Show();Activate();entry.Focus();entry.ScrollToCaret();entry.AnchorIme();
            hadForeground=InForeground;
        });
    }
    internal void Place(WallCommand c)
    {
        InScreenPixels(()=>{
            if(Visible)screen=Screen.FromControl(this).Bounds;
            Arrange(c);
        });
    }
    private void Arrange(WallCommand c)
    {
        // Use the monitor of the click and the page's normalized input bounds.
        // No global keyboard or mouse hooks. Never keep the field topmost.
        int w=Math.Max(120,Math.Min(620,(int)Math.Round(c.width*screen.Width)));
        int h=Math.Max(14,Math.Min(210,(int)Math.Round(c.height*screen.Height)));
        int x=screen.Left+(int)Math.Round(c.left*screen.Width);
        int y=screen.Top+(int)Math.Round(c.top*screen.Height);
        // Apply the borderless style before the very first size request.
        // Otherwise WinForms enforces the minimum height of a titled window.
        if(!IsHandleCreated)CreateHandle();
        entry.Prepare();
        // CSS uses a 30px box for a single line, followed by 22px per row.
        // The desktop editor may be measured in different logical units.
        double scale=fieldScale==0?1:fieldScale;
        if(h<=30 && (c.op!="layout" || Rows==1))scale=h/30.0;
        if(scale!=fieldScale){
            fieldScale=scale;
            int pixels=Math.Max(8,(int)Math.Round(15*scale));
            // GDI's Chinese line spacing can exceed Font.Height. Choose the
            // size once so expansion to six rows never changes word wrapping.
            for(;;pixels--){
                var previous=editorFont;
                editorFont=new Font("Microsoft YaHei UI",pixels,FontStyle.Regular,GraphicsUnit.Pixel);
                entry.Font=editorFont;
                if(previous!=null)previous.Dispose();
                using(var g=entry.CreateGraphics())lineHeight=entry.Line(g,false);
                if(pixels<=8 || lineHeight*6<=Math.Round(140*scale))break;
            }
        }
        entry.LinePixels=lineHeight;
        int lines=Math.Max(1,Math.Min(6,(int)Math.Round((h/fieldScale-8)/22)));
        int top=Math.Max(0,(h-lineHeight*lines)/2-(int)Math.Round(1.5*fieldScale));
        Padding=new Padding(2,top,2,0);
        Bounds=new Rectangle(Math.Max(screen.Left,Math.Min(x,screen.Right-w)),
            Math.Max(screen.Top,Math.Min(y,screen.Bottom-h)),w,h);
        if(entry.Focused && !entry.Composing)entry.ScrollToCaret();
        entry.AnchorIme();
    }
    internal void Commit(bool enter,bool escape=false)
    {
        var callback=complete;
        if(callback==null)return;
        string value=entry.Text.Replace("\r\n","\n");
        Dismiss();callback(value,enter,escape);
    }
    internal void Dismiss()
    {
        complete=null;
        hadForeground=ownerActive=false;
        pendingBlur.Stop();
        Hide();entry.Composing=false;entry.Clear();entry.ClearUndo();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){complete=null;pendingBlur.Dispose();}
        base.Dispose(disposing);
        if(disposing && editorFont!=null){editorFont.Dispose();editorFont=null;}
    }
}
