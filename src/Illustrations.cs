using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

internal sealed partial class FairyInput
{
    private readonly Bitmap eye=LoadArt("Eye",new Rectangle(61,62,544,544),96,96),
        desk=LoadArt("Workshop",new Rectangle(0,312,1433,494),412,142);
    private static Bitmap LoadArt(string name,Rectangle sourceArea,int width,int height)
    {
        // Decode once at display size. Repaints never resample a full HD frame.
        using(var data=typeof(FairyInput).Assembly.GetManifestResourceStream(name))
        using(var source=Image.FromStream(data)) {
            var art=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(art)) {
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(source,new Rectangle(0,0,width,height),sourceArea,GraphicsUnit.Pixel);
            }
            return art;
        }
    }
    private sealed class Picture : Panel
    {
        internal Picture() { DoubleBuffered=true;ResizeRedraw=true; }
    }
    private static void Glow(Graphics g,float x,float y,float rx,float ry,Color color)
    {
        using(var shape=new GraphicsPath()) {
            shape.AddEllipse(x-rx,y-ry,2*rx,2*ry);
            using(var b=new PathGradientBrush(shape)) {
                b.CenterPoint=new PointF(x,y);b.CenterColor=color;
                b.SurroundColors=new[]{Color.FromArgb(0,color)};
                g.FillPath(b,shape);
            }
        }
    }
    private void DrawEye(Graphics g,int cx,int cy,int size)
    {
        var state=g.Save();
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        g.DrawImage(eye,new Rectangle(cx-size/2,cy-size/2,size,size));
        g.Restore(state);
    }
    private static void Caption(Graphics g,string text,Font font,Color color,Rectangle r,bool center=false)
    {
        using(font) TextRenderer.DrawText(g,text,font,r,color,Txt|(center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
    }
    // Only render when a window needs repainting. All imagery comes from the
    // desktop project and stays embedded in the standalone executable.
    private void Banner(PaintEventArgs e)
    {
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        var bounds=new Rectangle(0,0,528,142);
        var state=g.Save();
        using(var path=Round(bounds,13)) g.SetClip(path);
        using(var fill=new SolidBrush(RGB(0x102639)))g.FillRectangle(fill,bounds);
        g.DrawImageUnscaled(desk,116,0);
        using(var fade=new LinearGradientBrush(bounds,Color.Black,Color.Black,0f)) {
            fade.InterpolationColors=new ColorBlend{
                Positions=new[]{0f,.23f,.43f,.64f,1f},
                Colors=new[]{RGB(0x122e42),RGB(0x10273a),Color.FromArgb(219,14,32,48),Color.FromArgb(20,10,22,41),Color.FromArgb(24,13,24,36)}
            };
            g.FillRectangle(fade,bounds);
        }
        using(var pen=new Pen(Color.FromArgb(17,144,223,245))) {
            for(int x=0;x<250;x+=21)for(int y=8;y<142;y+=21)g.DrawLine(pen,x,y,x+1,y);
        }
        Glow(g,48,4,186,94,Color.FromArgb(30,53,169,231));
        g.Restore(state);
        Surface(g,bounds,13,Color.Transparent,RGB(0x294459));
        Caption(g,"CT-003   /   WORKSHOP",new Font("Consolas",9.7f,FontStyle.Bold),accent,new Rectangle(25,20,225,24));
        Caption(g,"录像店工作间",UiFont(18,true),ink,new Rectangle(23,45,266,40));
        Glyph(g,Mark.Keyboard,RGB(0xb3d4e6),35,106,19);
        Caption(g,"双击键盘，输入消息",UiFont(10),RGB(0xc0d7e8),new Rectangle(52,92,222,28));
    }

    private static void Sample(Graphics g,bool playing)
    {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        Surface(g,new Rectangle(0,0,528,122),12,RGB(0x13283c),RGB(0x263e54));
        var color=playing ? mint : accent;
        var start=23;
        for(int i=0;i<96;i++) {
            double peak=0.5+0.24*Math.Sin(i*.27)+.22*Math.Cos(i*.42);
            int height=(int)(1+peak*(7+Math.Sin(i*1.6)*8+Math.Pow(Math.Sin(i*2.1),2)*15));
            using(var p=new Pen(Color.FromArgb(105+(int)(peak*132),color),2.4f) {StartCap=LineCap.Round,EndCap=LineCap.Round})
                g.DrawLine(p,start+5*i,37-height,start+5*i,37+height);
        }
        Caption(g,"“你好，主人，工作间的语音系统已就绪。”",UiFont(10.6f),ink,new Rectangle(8,73,512,30),true);
    }
    private static void Numbered(Control parent,int number,int y,string title,string detail)
    {
        var numberView=new Picture();numberView.SetBounds(0,y+1,32,32);parent.Controls.Add(numberView);
        numberView.Paint+=(s,e)=>{
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Dot(g,RGB(0x1a374b),16,16,15);
            Caption(g,number.ToString(),new Font("Segoe UI",10.5f,FontStyle.Bold),accent,new Rectangle(0,0,32,31),true);
        };
        LabelAt(parent,title,43,y,482,24,10.4f,ink,true);
        LabelAt(parent,detail,43,y+26,482,22,9.4f,muted);
    }
}
