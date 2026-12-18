using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed partial class FairyInput
{
    private static Color RGB(int rgb) { return Color.FromArgb(255,Color.FromArgb(rgb)); }
    private static readonly Color dark=RGB(0x101b28), rail=RGB(0x0a1320), field=RGB(0x0b1623),
        ink=RGB(0xeff7ff), muted=RGB(0x9db2c8), hint=RGB(0x7f96ae), accent=RGB(0x7ddfff),
        edge=RGB(0x2b3e51), soft=RGB(0x172839), warning=RGB(0xffbf88), mint=RGB(0x74e4c2);
    private const TextFormatFlags Txt=TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|
        TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis;
    private static Font UiFont(float size,bool bold=false)
    {
        return new Font("Microsoft YaHei UI",size,bold ? FontStyle.Bold : FontStyle.Regular);
    }
    private static GraphicsPath Round(RectangleF r,float radius)
    {
        float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        var path=new GraphicsPath();
        path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);
        path.CloseFigure();
        return path;
    }
    private static void Surface(Graphics g,Rectangle r,int radius,Color fill,Color border)
    {
        using(var path=Round(new RectangleF(r.X+.5f,r.Y+.5f,r.Width-1.5f,r.Height-1.5f),radius)) {
            if(fill.A>0) using(var brush=new SolidBrush(fill)) g.FillPath(brush,path);
            if(border.A>0) using(var pen=new Pen(border)) g.DrawPath(pen,path);
        }
    }
    private static void Dot(Graphics g,Color color,float x,float y,float radius)
    {
        using(var brush=new SolidBrush(color)) g.FillEllipse(brush,x-radius,y-radius,radius*2,radius*2);
    }
    private static void Trace(Graphics g,Pen p,params int[] pairs)
    {
        var points=new Point[pairs.Length/2];
        for(int n=0;n<points.Length;n++) points[n]=new Point(pairs[2*n],pairs[2*n+1]);
        g.DrawLines(p,points);
    }
    private enum Mark { None,Chat,Model,Voice,Mic,Screen,Minimize,Close,Collapse,Expand,Refresh,Copy,
        Next,Save,Send,Stop,Play,Volume,Silent,Trash,Eye,Hide,Down,Lock,Key,Undo,Keyboard,Clock,Check,Phone }
    private static void Glyph(Graphics g,Mark type,Color color,float cx,float cy,float size)
    {
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(cx-size/2,cy-size/2);
        g.ScaleTransform(size/24,size/24);
        using(var p=new Pen(color,1.8f) {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
        using(var fill=new SolidBrush(color)) {
            switch(type) {
                case Mark.Phone:
                    using(var path=new GraphicsPath()){
                        path.AddBezier(3,4,1,12,12,23,20,21);path.AddLine(20,21,21,16);
                        path.AddLine(21,16,16,14);path.AddLine(16,14,14,16);
                        path.AddBezier(14,16,11,15,9,13,8,10);
                        path.AddLine(8,10,10,8);path.AddLine(10,8,8,3);path.CloseFigure();g.DrawPath(p,path);
                    }break;
                case Mark.Chat:
                    using(var path=new GraphicsPath()) {
                        path.AddArc(2,3,9,9,180,90);path.AddArc(13,3,9,9,270,90);
                        path.AddArc(13,10,9,9,0,90);path.AddLine(11,19,6,22);path.AddLine(6,22,6,18.8f);
                        path.AddArc(2,10,9,9,100,80);path.CloseFigure();g.DrawPath(p,path);
                    }
                    for(int x=8;x<=16;x+=4) Dot(g,color,x,11,1.1f);break;
                case Mark.Screen:
                    using(var r=Round(new RectangleF(2,4,20,14),2.5f)) g.DrawPath(p,r);
                    g.DrawLine(p,12,18,12,21);g.DrawLine(p,8,21,16,21);break;
                case Mark.Model:
                    Trace(g,p,12,2,22,7,12,12,2,7,12,2);Trace(g,p,2,12,12,17,22,12);
                    Trace(g,p,2,17,12,22,22,17);break;
                case Mark.Voice:
                    p.Width=2.2f;int[] h={2,6,10,5,8,3};
                    for(int i=0;i<h.Length;i++) g.DrawLine(p,2+i*4,12-h[i],2+i*4,12+h[i]);break;
                case Mark.Mic:
                    using(var r=Round(new RectangleF(8.5f,2,7,12),3.5f)) g.DrawPath(p,r);
                    g.DrawArc(p,5,5,14,13,0,180);g.DrawLine(p,12,18,12,22);g.DrawLine(p,9,22,15,22);break;
                case Mark.Minimize:g.DrawLine(p,5,12,19,12);break;
                case Mark.Close:g.DrawLine(p,5,5,19,19);g.DrawLine(p,19,5,5,19);break;
                case Mark.Collapse:case Mark.Expand:
                    using(var r=Round(new RectangleF(2,4,20,16),2.5f)) g.DrawPath(p,r);
                    g.DrawLine(p,9,5,9,19);
                    if(type==Mark.Collapse) Trace(g,p,17,9,14,12,17,15);else Trace(g,p,14,9,17,12,14,15);break;
                case Mark.Refresh:
                    g.DrawArc(p,4,4,16,16,-85,210);g.DrawArc(p,4,4,16,16,140,115);
                    Trace(g,p,3,5,3,11,9,11);break;
                case Mark.Copy:
                    using(var r=Round(new RectangleF(8,8,13,13),2.5f)) g.DrawPath(p,r);
                    Trace(g,p,5,16,3,16,3,3,16,3,16,5);break;
                case Mark.Next:Trace(g,p,4,12,20,12);Trace(g,p,14,6,20,12,14,18);break;
                case Mark.Save:case Mark.Check:p.Width=2.3f;Trace(g,p,4,12,10,18,21,6);break;
                case Mark.Send:Trace(g,p,3,10,21,3,14,21,11,13,3,10);g.DrawLine(p,11,13,20,4);break;
                case Mark.Stop:using(var r=Round(new RectangleF(4,4,16,16),3)) g.FillPath(fill,r);break;
                case Mark.Play:g.FillPolygon(fill,new[]{new Point(6,3),new Point(20,12),new Point(6,21)});break;
                case Mark.Volume:case Mark.Silent:
                    Trace(g,p,2,9,6,9,11,4,11,20,6,15,2,15,2,9);
                    if(type==Mark.Volume) { g.DrawArc(p,8,7,10,10,-50,100);g.DrawArc(p,5,3,17,18,-48,96); }
                    else { g.DrawLine(p,16,9,22,15);g.DrawLine(p,16,15,22,9); }break;
                case Mark.Trash:Trace(g,p,3,6,21,6);Trace(g,p,8,6,9,3,15,3,16,6);
                    Trace(g,p,5,6,6,21,18,21,19,6);g.DrawLine(p,10,10,10,17);g.DrawLine(p,14,10,14,17);break;
                case Mark.Eye:case Mark.Hide:
                    g.DrawBezier(p,1,12,7,2,17,2,23,12);g.DrawBezier(p,1,12,7,22,17,22,23,12);
                    g.DrawEllipse(p,9,9,6,6);if(type==Mark.Hide)g.DrawLine(p,3,3,21,21);break;
                case Mark.Down:Trace(g,p,5,9,12,16,19,9);break;
                case Mark.Lock:
                    g.DrawArc(p,7,2,10,12,180,180);g.DrawLine(p,7,8,7,10);g.DrawLine(p,17,8,17,10);
                    using(var r=Round(new RectangleF(4,10,16,11),2))g.DrawPath(p,r);
                    g.DrawLine(p,12,14,12,17);break;
                case Mark.Key:g.DrawEllipse(p,2,3,12,12);Trace(g,p,12,13,21,22);Trace(g,p,16,17,19,14);break;
                case Mark.Undo:Trace(g,p,8,4,3,9,8,14);g.DrawLine(p,4,9,14,9);g.DrawArc(p,9,9,12,11,-90,180);g.DrawLine(p,15,20,10,20);break;
                case Mark.Keyboard:
                    using(var r=Round(new RectangleF(1,5,22,14),2)) g.DrawPath(p,r);
                    for(int x=6;x<=18;x+=4) { Dot(g,color,x,9,.9f);Dot(g,color,x,12,.9f); }
                    g.DrawLine(p,8,15,16,15);break;
                case Mark.Clock:g.DrawEllipse(p,3,3,18,18);Trace(g,p,12,7,12,12,16,14);break;
            }
        }
        g.Restore(state);
    }

    private enum Style { Main, Quiet, Outline, Ghost, Nav, Danger, Window, Chip }
    private sealed class Tool : Button
    {
        internal Mark Symbol;
        internal Style Kind;
        internal bool Active, Small;
        private bool hover, down;
        internal Tool()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
                ControlStyles.ResizeRedraw,true);
            FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0;
            UseVisualStyleBackColor=false; Cursor=Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e);hover=true;Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e);hover=false;Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e);down=true;Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e);down=false;Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e);if(!Capture)down=false;Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            var bg=Parent.BackColor;
            g.Clear(bg);
            bool hot=Enabled && hover;
            var fg=muted;var fill=Color.Transparent;var line=Color.Transparent;
            if(Kind==Style.Main) {
                fill=BackColor;fg=rail;
                if(hot) fill=ControlPaint.Light(fill,down?.05f:.28f);
            } else if(Kind==Style.Nav) {
                if(Active) { fill=RGB(0x14314a);fg=accent; }
                else if(hot) { fill=soft;fg=ink; }
            } else if(Kind==Style.Chip) {
                if(Active) { fill=RGB(0x1e3b51);fg=accent;line=RGB(0x30576a); }
                else if(hot) { fill=soft;fg=ink; }
            } else {
                if(Kind==Style.Quiet || Kind==Style.Outline) { fill=soft;fg=ink; }
                if(Kind==Style.Outline) line=edge;
                if(Kind==Style.Danger) fg=RGB(0xd9a6a7);
                if(hot) { fill=Symbol==Mark.Close || Kind==Style.Danger ? RGB(0x66313c) : RGB(0x20394e);fg=ink; }
            }
            if(!Enabled) { fg=RGB(0x65788d);fill=Kind==Style.Main?edge:Color.Transparent; }
            if(hot && down && Kind!=Style.Main) fill=RGB(0x274863);
            var rect=ClientRectangle;
            Surface(g,rect,Kind==Style.Nav?10:8,fill,line);
            if(Kind==Style.Nav && Active) {
                Surface(g,new Rectangle(0,11,4,Height-22),2,accent,Color.Transparent);
            }
            int mid=Height/2+(hot&&down?1:0);
            var text=Small?"":Text;
            int symbol=Symbol==Mark.None ? 0 : Kind==Style.Nav ? 19 : 17;
            int gap=symbol>0 && text!="" ? (Kind==Style.Nav ? 12 : 7) : 0;
            int length=TextRenderer.MeasureText(g,text,Font,new Size(2400,120),
                TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
            int left=Kind==Style.Nav && !Small ? 15 : (Width-symbol-gap-length)/2;
            if(symbol>0) Glyph(g,Symbol,fg,left+symbol/2,mid,symbol);
            if(text.Length>0) {
                int x=left+symbol+gap;
                TextRenderer.DrawText(g,text,Font,new Rectangle(x,mid-Height/2,Math.Max(0,Width-x-3),Height),fg,Txt);
            }
            if(Focused && ShowFocusCues)
                Surface(g,new Rectangle(3,3,Width-6,Height-6),6,Color.Transparent,Kind==Style.Main?rail:accent);
        }
    }

    private sealed class Card : Panel
    {
        internal Color FillColor=field, Stroke=edge;
        internal int Radius=10;
        internal Control FocusTarget;
        internal Card() { DoubleBuffered=true;ResizeRedraw=true; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g=e.Graphics;g.Clear(Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            Surface(g,ClientRectangle,Radius,FillColor,FocusTarget!=null&&FocusTarget.Focused ? accent : Stroke);
        }
    }
    private sealed class Switch : CheckBox
    {
        internal Switch()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
            AutoSize=false;Cursor=Cursors.Hand;TextAlign=ContentAlignment.MiddleLeft;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.Clear(Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            int y=Height/2;
            Surface(g,new Rectangle(Width-41,y-11,41,23),11,Checked?accent:RGB(0x334a5e),
                Focused&&ShowFocusCues ? ink : Color.Transparent);
            Dot(g,Checked?rail:ink,Width-(Checked?12:30),y,7.5f);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(0,0,Width-53,Height),ink,Txt);
        }
    }
    private sealed class Selector : ComboBox
    {
        internal Selector()
        {
            DrawMode=DrawMode.OwnerDrawFixed;DropDownStyle=ComboBoxStyle.DropDownList;
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
            FlatStyle=FlatStyle.Flat;ItemHeight=33;
            Font=UiFont(10.5f);ForeColor=ink;BackColor=field;Cursor=Cursors.Hand;
        }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e);Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e);Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e);Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Parent.BackColor);
            Surface(g,ClientRectangle,8,field,Focused?accent:edge);
            TextRenderer.DrawText(g,SelectedIndex<0?"未找到可用语音":GetItemText(SelectedItem),Font,
                new Rectangle(13,0,Width-50,Height),ink,Txt);
            Glyph(g,Mark.Down,muted,Width-20,Height/2,16);
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if(e.Index<0) return;
            bool chosen=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(chosen?RGB(0x1b425d):field)) e.Graphics.FillRectangle(b,e.Bounds);
            var bounds=e.Bounds;bounds.Inflate(-10,0);
            TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,bounds,chosen?accent:ink,Txt);
        }
    }

    private sealed class TrayStyle : ToolStripProfessionalRenderer
    {
        private readonly Mark[] symbols={Mark.Model,Mark.Screen,Mark.Clock,Mark.Stop,Mark.None,Mark.Close};
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) {}
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {e.Graphics.Clear(dark);}
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
            using(var p=new Pen(edge))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            if(e.Item.Selected)Surface(g,new Rectangle(2,0,e.Item.Width-4,e.Item.Height),6,RGB(0x1b354a),Color.Transparent);
            int n=e.ToolStrip.Items.IndexOf(e.Item);
            if(n>=0&&n<symbols.Length)Glyph(g,symbols[n],e.Item.Selected?accent:muted,16,e.Item.Height/2,16);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
            // WinForms measures the label before the menu item's vertical
            // padding. Use the same full row as the glyph and hover surface.
            var r=e.TextRectangle;
            e.TextRectangle=new Rectangle(r.Left,0,r.Width,e.Item.Height);
            e.TextFormat|=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter;
            e.TextColor=e.Item.Selected?accent:ink;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
            using(var p=new Pen(edge))e.Graphics.DrawLine(p,6,2,e.Item.Width-6,2);
        }
    }
    private readonly ToolTip tips=new ToolTip {InitialDelay=430,ReshowDelay=120,AutoPopDelay=5500,ShowAlways=true};
    private static Label LabelAt(Control holder,string text,int x,int y,int w,int h,float size,Color color,bool bold=false)
    {
        var label=new Label {Text=text,TextAlign=ContentAlignment.MiddleLeft,ForeColor=color,Font=UiFont(size,bold),UseMnemonic=false};
        label.SetBounds(x,y,w,h);holder.Controls.Add(label);return label;
    }
    private static Tool ActionAt(Control holder,string text,Mark icon,Style kind,int x,int y,int w,int h,Tool button=null)
    {
        button=button??new Tool();
        button.SetBounds(x,y,w,h);
        button.Text=text;button.Symbol=icon;button.Kind=kind;
        button.BackColor=kind==Style.Main ? accent : holder.BackColor;
        button.Font=UiFont(kind==Style.Nav?10.8f:10,kind==Style.Main);
        holder.Controls.Add(button);
        return button;
    }
    private static void PlaceEntry(Card panel,TextBox box,string name,string cue,int x,int y,int w,int h)
    {
        box.AccessibleName=name;box.BackColor=panel.FillColor;box.ForeColor=ink;box.BorderStyle=BorderStyle.None;
        box.SetBounds(x,y,w,h);
        panel.Controls.Add(box);
        panel.FocusTarget=box;
        box.GotFocus+=(s,e)=>panel.Invalidate();
        box.LostFocus+=(s,e)=>panel.Invalidate();
        panel.MouseDown+=(s,e)=>box.Focus();
        if(String.IsNullOrEmpty(cue))return;
        var low=LabelAt(panel,cue,x+1,y,w-4,Math.Min(h,box.Font.Height+2),box.Font.SizeInPoints,hint);
        low.Font=box.Font;low.Cursor=Cursors.IBeam;low.BringToFront();
        low.Click+=(s,e)=>box.Focus();
        Action update=()=>{low.Visible=box.TextLength==0 && !box.Focused;};
        box.TextChanged+=(s,e)=>update();box.GotFocus+=(s,e)=>update();box.LostFocus+=(s,e)=>update();update();
    }
    private void FieldAt(Control holder,TextBox box,string name,int x,int y,int w,int h,string cue="",bool secret=false)
    {
        var panel=new Card{BackColor=field,Radius=8};panel.SetBounds(x,y,w,h);
        holder.Controls.Add(panel);
        box.UseSystemPasswordChar=secret;
        int padding=box.Multiline ? 10 : (h-box.PreferredHeight)/2+1;
        PlaceEntry(panel,box,name,cue,13,padding,w-(secret?58:26),h-2*padding+2);
        if(!secret) return;
        var reveal=ActionAt(panel,"",Mark.Eye,Style.Ghost,w-38,(h-32)/2,32,32);
        reveal.AccessibleName="显示或隐藏"+name;
        tips.SetToolTip(reveal,reveal.AccessibleName);
        Action<bool> mask=hidden=>{
            box.UseSystemPasswordChar=hidden;
            reveal.Symbol=hidden?Mark.Eye:Mark.Hide;reveal.Invalidate();
        };
        reveal.Click+=(s,e)=>mask(!box.UseSystemPasswordChar);
        box.VisibleChanged+=(s,e)=>{if(!box.Visible)mask(true);};
        Deactivate+=(s,e)=>mask(true);
    }
}
