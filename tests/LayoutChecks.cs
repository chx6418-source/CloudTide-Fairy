using System;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;

internal static partial class WindowChecks
{
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Point point);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr hwnd);
    [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr hwnd,IntPtr context);
    [DllImport("imm32.dll")] static extern bool ImmGetCandidateWindow(IntPtr context,uint index,out Candidate candidate);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hwnd);
    static void CheckInputThread(Assembly assembly)
    {
        var owner=window.Handle;
        var before=GetDpiForWindow(owner);
        var type=assembly.GetType("WallpaperEditor",true);
        using(var host=(IDisposable)Activator.CreateInstance(type,true)){
            var editor=(Form)type.GetField("view",Private).GetValue(host);
            uint dpi=0,ime=0;
            Action read=()=>{
                var control=editor.Controls[0].Handle;
                dpi=GetDpiForWindow(control);ime=GetDpiForWindow(ImmGetDefaultIMEWnd(control));
            };
            if(editor.InvokeRequired)editor.Invoke(read);else read();
            Check(dpi!=0 && dpi==ime && GetDpiForWindow(owner)==before,
                "system IME shares editor DPI without rescaling settings, input="+dpi+" IME="+ime+" settings="+before);
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct Candidate {public uint index,style;public Point p;public Bounds area;}
    [StructLayout(LayoutKind.Sequential)] struct Position {public int size,offset;public Point p;public int height;public Bounds area;}
    static void CheckImeAnchor(Form input,TextBox box,object c,string text,int cursor,string label)
    {
        box.Text=text;box.Select(cursor,0);
        input.GetType().GetMethod("Place",Private).Invoke(input,new[]{c});
        var hwnd=box.Handle;
        var before=SetThreadDpiAwarenessContext(new IntPtr(-4));
        var memory=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Position)));
        try{
            var local=box.GetPositionFromCharIndex(cursor);
            var expected=local;ClientToScreen(hwnd,ref expected);
            var start=Point.Empty;ClientToScreen(hwnd,ref start);
            SendMessage(hwnd,0x10D,IntPtr.Zero,IntPtr.Zero);
            var position=new Position {size=Marshal.SizeOf(typeof(Position))};
            Marshal.StructureToPtr(position,memory,false);
            var ok=SendMessage(hwnd,0x288,(IntPtr)6,memory);
            position=(Position)Marshal.PtrToStructure(memory,typeof(Position));
            Check(ok!=IntPtr.Zero && Math.Abs(position.p.X-expected.X)<=2 && Math.Abs(position.p.Y-expected.Y)<=2 &&
                position.height>=8 && position.area.l==start.X && position.area.t==start.Y &&
                position.area.r==start.X+box.ClientSize.Width && position.area.b==start.Y+box.ClientSize.Height,
                "IME screen anchor "+label+" expected="+expected+" actual="+position.p+" line="+position.height);
            IntPtr context=ImmGetContext(hwnd);
            if(context!=IntPtr.Zero){
                try{
                    Candidate form;
                    Check(ImmGetCandidateWindow(context,0,out form) && form.style==0x80 &&
                        Math.Abs(form.p.X-local.X)<=2 && form.area.t<=local.Y && form.area.b>=local.Y+position.height,
                        "candidate excludes current line in edit client pixels "+label);
                    if(cursor>0){
                        box.Select(0,0);
                        var first=box.GetPositionFromCharIndex(0);
                        SendMessage(hwnd,0x0101,(IntPtr)Keys.Home,IntPtr.Zero);
                        Check(ImmGetCandidateWindow(context,0,out form) &&
                            Math.Abs(form.p.X-first.X)<=2 && Math.Abs(form.p.Y-first.Y)<=2,
                            "candidate follows caret navigation without a new composition "+label);
                    }
                }finally{ImmReleaseContext(hwnd,context);}
            }
            SendMessage(hwnd,0x10E,IntPtr.Zero,IntPtr.Zero);
        }finally{Marshal.FreeHGlobal(memory);SetThreadDpiAwarenessContext(before);}
    }
    static void PumpEditor(int milliseconds)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<milliseconds){
            Application.DoEvents();
            System.Threading.Thread.Sleep(8);
        }
    }
    static void CheckEditorCommands(Form input,TextBox box)
    {
        int count=0;
        string value=null;
        bool sent=false,escape=false;
        Action<string,bool,bool> done=(text,enter,cancel)=>{count++;value=text;sent=enter;escape=cancel;};
        var callback=input.GetType().GetField("complete",Private);
        var key=typeof(Control).GetMethod("OnKeyDown",Private);
        callback.SetValue(input,done);
        box.Text="第一行";
        var newline=new KeyEventArgs(Keys.Shift|Keys.Enter);
        key.Invoke(box,new object[]{newline});
        Check(!newline.SuppressKeyPress && count==0 && box.AcceptsReturn,"Shift+Enter stays in the editor");
        box.AppendText("\r\n第二行");
        key.Invoke(box,new object[]{new KeyEventArgs(Keys.Enter)});
        Check(count==1 && sent && !escape && value=="第一行\n第二行" && box.TextLength==0,
            "Enter submits the two lines exactly once");
        callback.SetValue(input,done);
        var blur=typeof(Form).GetMethod("OnDeactivate",Private);
        var back=typeof(Form).GetMethod("OnActivated",Private);
        box.Text="未发送";box.Select(1,1);
        blur.Invoke(input,new object[]{EventArgs.Empty});
        PumpEditor(100);
        Check(count==1 && box.SelectedText=="发","transient deactivation leaves the draft and selection intact");
        back.Invoke(input,new object[]{EventArgs.Empty});
        PumpEditor(850);
        Check(count==1 && box.SelectedText=="发","reactivating cancels the pending blur, including its old deadline");
        blur.Invoke(input,new object[]{EventArgs.Empty});
        PumpEditor(850);
        Check(count==2 && !sent && !escape && value=="未发送","focus loss returns the draft without submitting it");
        callback.SetValue(input,done);
        box.Text=value;
        blur.Invoke(input,new object[]{EventArgs.Empty});
        key.Invoke(box,new object[]{new KeyEventArgs(Keys.Escape)});
        Check(count==3 && !sent && escape,"Escape during a blur immediately returns the reopened draft");
        callback.SetValue(input,done);
        box.Text="重新输入";
        PumpEditor(850);
        Check(count==3 && box.Text=="重新输入","previous blur cannot close the next edit");
        blur.Invoke(input,new object[]{EventArgs.Empty});
        key.Invoke(box,new object[]{new KeyEventArgs(Keys.Enter)});
        Check(count==4 && sent && value=="重新输入","Enter during pending blur submits only the current edit");
        PumpEditor(850);
        Check(count==4,"blur cannot duplicate the Enter receipt");
        callback.SetValue(input,done);
        var composing=box.GetType().GetField("Composing",Private);
        box.Text="输入法";composing.SetValue(box,true);
        blur.Invoke(input,new object[]{EventArgs.Empty});
        key.Invoke(box,new object[]{new KeyEventArgs(Keys.Enter)});
        PumpEditor(700);
        Check(count==4 && box.Text=="输入法","IME candidate selection cannot submit or hit the ordinary blur deadline");
        back.Invoke(input,new object[]{EventArgs.Empty});
        PumpEditor(700);
        Check(count==4,"IME reactivation cancels the outstanding composition timeout");
        blur.Invoke(input,new object[]{EventArgs.Empty});
        PumpEditor(1550);
        Check(count==5 && value=="输入法" && !sent && !escape && !(bool)composing.GetValue(box),
            "a lasting IME blur saves the draft once and resets composition for the next edit");
    }
    // Measure the rendered pixels, not just the rectangles supplied to GDI.
    static double InkCenter(Bitmap image,Rectangle area)
    {
        int top=image.Height,bottom=-1;
        area.Intersect(new Rectangle(Point.Empty,image.Size));
        for(int y=area.Top;y<area.Bottom;y++)
            for(int x=area.Left;x<area.Right;x++)
                if(image.GetPixel(x,y).G>104){top=Math.Min(top,y);bottom=Math.Max(bottom,y);}
        return bottom<0?Double.NaN:(top+bottom+1)/2.0;
    }
    static void CheckLayout(Assembly assembly,string output)
    {
        CheckInputThread(assembly);
        var menu=icon.ContextMenuStrip;
        menu.PerformLayout();
        menu.Size=menu.GetPreferredSize(Size.Empty);
        using(var image=new Bitmap(menu.Width,menu.Height)){
            menu.DrawToBitmap(image,menu.ClientRectangle);
            if(output!=null)
                image.Save(Path.Combine(output,"tray.png"),System.Drawing.Imaging.ImageFormat.Png);
            foreach(ToolStripItem item in menu.Items){
                if(item is ToolStripSeparator)continue;
                var r=item.Bounds;
                int split=r.X+27;
                double glyph=InkCenter(image,Rectangle.FromLTRB(r.X,r.Top,split,r.Bottom));
                double text=InkCenter(image,Rectangle.FromLTRB(split,r.Top,r.Right,r.Bottom));
                Check(Math.Abs(glyph-text)<=1.5 && Math.Abs(text-(r.Top+r.Height/2.0))<=1.5,
                    item.Text+" icon="+glyph+" text="+text+" row="+(r.Top+r.Height/2.0));
            }
        }
        var type=assembly.GetType("WallpaperInput",true);
        var command=assembly.GetType("WallCommand",true);
        foreach(int height in new[]{30,24,20,15}){
            using(var input=(Form)Activator.CreateInstance(type,true)){
                var box=(TextBox)input.Controls[0];
                type.GetField("screen",Private).SetValue(input,new Rectangle(0,0,1600,1000));
                var c=Activator.CreateInstance(command,true);
                command.GetProperty("width").SetValue(c,.25,null);
                command.GetProperty("height").SetValue(c,height/1000.0,null);
                var threadDpi=GetThreadDpiAwarenessContext();
                type.GetMethod("Place",Private).Invoke(input,new[]{c});
                var handle=input.Handle;
                var editHandle=box.Handle;
                if(height==30) {
                    Check(GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(handle))==2 &&
                        GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(editHandle))==2,
                        "editor and text box draw at monitor DPI, actual="+GetDpiForWindow(editHandle));
                    Check(threadDpi==GetThreadDpiAwarenessContext(),"editor leaves settings and tray DPI unchanged");
                }
                box.Text="和 Fairy 说点什么…";
                using(var image=new Bitmap(input.Width,input.Height)){
                    input.DrawToBitmap(image,input.ClientRectangle);
                    box.DrawToBitmap(image,box.Bounds);
                    if(output!=null)
                        image.Save(Path.Combine(output,"input-"+height+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    double text=InkCenter(image,input.ClientRectangle);
                    Check(input.Height==height && Math.Abs(text-height*.5)<=1.5,
                        "IME field="+height+" actual="+input.Height+" text="+text+" entry="+box.Bounds);
                }
                box.Clear();
                using(var image=new Bitmap(input.Width,input.Height)){
                    input.DrawToBitmap(image,input.ClientRectangle);
                    box.DrawToBitmap(image,box.Bounds);
                    double hint=InkCenter(image,input.ClientRectangle);
                    Check(Double.IsNaN(InkCenter(image,new Rectangle(box.Left,box.Top,3,box.Height))),
                        "placeholder clears the blinking caret at height "+height);
                    if(output!=null)
                        image.Save(Path.Combine(output,"hint-"+height+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    Check(Math.Abs(hint-height*.5)<=1,"placeholder in "+height+"px field center="+hint);
                }
                command.GetProperty("op").SetValue(c,"layout",null);
                foreach(int lines in new[]{2,6,1}){
                    box.Text=String.Join("\r\n",Array.ConvertAll(new int[lines],i=>"中文 Aa"));
                    int next=(int)Math.Round((lines*22+8)*height/30.0);
                    command.GetProperty("height").SetValue(c,next/1000.0,null);
                    type.GetMethod("Place",Private).Invoke(input,new[]{c});
                    var last=box.GetPositionFromCharIndex(box.TextLength-1);
                    int extent=last.Y+box.Font.Height;
                    Check(input.Height==next && extent<=box.Height+1 && last.Y>=0 &&
                        (lines>1||Math.Abs(box.Top+box.Font.Height/2.0-next*.5)<=2),
                        "resize "+height+" / "+lines+" lines, extent="+extent+" in "+box.Height+
                        " GDI="+TextRenderer.MeasureText("中文",box.Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Height);
                }
                command.GetProperty("left").SetValue(c,.37,null);
                command.GetProperty("top").SetValue(c,.73,null);
                CheckImeAnchor(input,box,c,"",0,"empty "+height);
                CheckImeAnchor(input,box,c,"输入处",2,"mid-line "+height);
                command.GetProperty("top").SetValue(c,.58,null);
                command.GetProperty("height").SetValue(c,height*1.73/1000.0,null);
                CheckImeAnchor(input,box,c,"上行\r\n下一行",5,"second row after resize "+height);
                if(height==30)CheckEditorCommands(input,box);
            }
        }
    }
}
