using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using T=CatTheme;

internal static class Desk
{
    internal static int U(this Control c,double value)=>(int)Math.Round(c.DeviceDpi*value/96);
    internal static Font Typeface(Control c,int px,bool bold=false)=>new("Segoe UI",c.U(px),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    internal static void Box(Graphics g,Rectangle r,Color fill,int d=10,Color? line=null,int width=1){
        if(r.Width<=1||r.Height<=1)return;
        using var p=new GraphicsPath();int k=Math.Clamp(2*d,1,Math.Min(r.Width,r.Height));
        p.AddArc(r.X,r.Y,k,k,180,90);p.AddArc(r.Right-k,r.Y,k,k,270,90);
        p.AddArc(r.Right-k,r.Bottom-k,k,k,0,90);p.AddArc(r.X,r.Bottom-k,k,k,90,90);p.CloseFigure();
        using var b=new SolidBrush(fill);g.FillPath(b,p);
        if(line.HasValue){using var pen=new Pen(line.Value,width);g.DrawPath(pen,p);}
    }
    internal static void Text(Graphics g,string value,Font f,Rectangle box,Color color,TextFormatFlags extra=0){
        if(box.Width>0)TextRenderer.DrawText(g,value,f,box,color,TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis|extra);
    }
    internal static void Glyph(Graphics g,string code,Rectangle box,Color color){
        using var f=new Font("Segoe Fluent Icons",Math.Max(9,(int)(box.Width*.78)),FontStyle.Regular,GraphicsUnit.Pixel);
        Text(g,code,f,box,color,TextFormatFlags.HorizontalCenter);
    }
    internal static unsafe Bitmap Cat(Coat coat,bool seated=false){
        using var bank=new Atlas(coat);
        var bitmap=new Bitmap(180,180,PixelFormat.Format32bppPArgb);
        var data=bitmap.LockBits(new(0,0,180,180),ImageLockMode.WriteOnly,bitmap.PixelFormat);
        try{
            var pixels=new Span<uint>((void*)data.Scan0,180*180);
            if(seated)bank.Seated(8,pixels);else bank.Expand(49*64+26*11+10,pixels,out _,out _);
        }
        finally{bitmap.UnlockBits(data);}
        return bitmap;
    }
}
internal class CanvasPanel:Panel{
    internal CanvasPanel(){DoubleBuffered=true;ResizeRedraw=true;}
}

internal sealed class DeskButton:Button{
    public bool Selected,Primary,Tile,Quiet,Segment;
    public string Glyph="",EndGlyph="";
    public Bitmap? Portrait;
    public int ColorChip=-1;
    bool hover;
    public DeskButton(string text,Action press,string glyph=""){
        Text=text;Glyph=glyph;AccessibleName=text;UseMnemonic=false;TabStop=true;Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        Click+=(_,_)=>press();
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        int u(double n)=>this.U(n);
        var g=e.Graphics;g.Clear(Parent?.BackColor??T.Paper);g.SmoothingMode=SmoothingMode.AntiAlias;
        var bg=Primary&&!Enabled?T.Panel:Primary?T.Accent:Selected||hover&&Enabled?T.Soft:Quiet?Parent?.BackColor??T.Paper:T.Panel;
        var fg=!Enabled?T.Muted:Primary||T.Contrast&&(Selected||hover)?T.AccentInk:Selected?T.Accent:T.Ink;
        Desk.Box(g,new(2,2,Width-5,Height-5),bg,u(Tile?11:8),Focused||Selected&&(Tile||Segment)?T.Accent:Tile||!Quiet&&!Primary?T.Line:null,Focused||Selected?u(2):1);
        int x=u(14),end=Width-u(12);
        if(ColorChip>=0){
            int cy=Height/2;
            using var outline=new SolidBrush(T.Ink);using var inside=new SolidBrush(T.Panel);
            using var color=new SolidBrush(Color.FromArgb(unchecked((int)0xff000000)|ColorChip));
            g.FillEllipse(outline,x,cy-u(10),u(20),u(20));
            g.FillEllipse(inside,x+u(1.5),cy-u(8.5),u(17),u(17));
            g.FillEllipse(color,x+u(3),cy-u(7),u(14),u(14));x+=u(25);
        }else if(Portrait!=null){
            int edge=Math.Min(Height-u(12),u(37));g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(Portrait,new Rectangle(x,(Height-edge)/2,edge,edge));x+=edge+u(9);
        }else if(Glyph.Length>0){
            Desk.Glyph(g,Glyph,new(x,0,u(23),Height),fg);x+=u(34);
        }
        string suffix=Tile&&Selected?"\ue73e":EndGlyph;
        if(suffix!=""&&Width>=u(163)){
            Desk.Glyph(g,suffix,new(end-u(18),0,u(18),Height),fg);end-=u(20);
        }
        if(Segment){x=u(4);end=Width-u(4);}
        using var font=Desk.Typeface(this,Segment?14:Tile?(Width<u(157)?12:14):15,Selected||Primary);
        Desk.Text(g,Text,font,new(x,0,end-x,Height),fg,Glyph==""&&!Tile&&Portrait==null?TextFormatFlags.HorizontalCenter:0);
        if(Focused&&Primary)ControlPaint.DrawFocusRectangle(g,new(u(6),u(6),Width-u(12),Height-u(12)),fg,bg);
    }
    protected override void Dispose(bool disposing){if(disposing)Portrait?.Dispose();base.Dispose(disposing);}
}
internal sealed class OptionRow:CheckBox
{
    string detail;
    bool over;
    internal bool Standalone;
    internal bool StartGroup,EndGroup;
    internal void Explain(string text){
        if(detail==text)return;
        AccessibleDescription=detail=text;Invalidate();
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;Invalidate();}
    internal OptionRow(string label,string note,Action? click=null){
        Text=label;detail=note;AccessibleName=label;AccessibleDescription=note;AutoCheck=click==null;TabStop=true;
        Cursor=Cursors.Hand;if(click!=null)Click+=(_,_)=>click();
        SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer,true);
    }
    protected override void OnPaint(PaintEventArgs e){
        int u(double n)=>this.U(n);
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        var bg=Enabled&&over?T.Soft:T.Panel;
        var ink=Enabled&&over&&T.Contrast?T.AccentInk:T.Ink;
        var muted=Enabled&&over&&T.Contrast?T.AccentInk:T.Muted;
        if(Standalone||StartGroup||EndGroup){
            g.Clear(Parent?.BackColor??T.Paper);
            int up=Standalone||StartGroup?0:u(11),down=Standalone||EndGroup?0:u(11);
            Desk.Box(g,new(0,-up,Width-1,Height+up+down-1),bg,u(10));
        }else g.Clear(bg);
        using var f=Desk.Typeface(this,15,true);using var s=Desk.Typeface(this,13);
        Desk.Text(g,Text,f,new(u(14),Height/2-u(21),Width-u(72),u(22)),Enabled?ink:muted);
        Desk.Text(g,detail,s,new(u(14),Height/2+u(1),Width-u(72),u(20)),muted);
        var b=new Rectangle(Width-u(54),Height/2-u(11),u(40),u(22));
        Desk.Box(g,b,Enabled?(Checked?T.Accent:T.Muted):T.Line,u(11));
        using var thumb=new SolidBrush(Enabled&&Checked?T.AccentInk:T.Panel);
        g.FillEllipse(thumb,b.Left+u(Checked?21:3),b.Top+u(3),u(16),u(16));
        if(!Standalone&&!EndGroup){using var p=new Pen(T.Line);g.DrawLine(p,u(14),Height-1,Width-u(14),Height-1);}
        if(Focused){using var edge=new Pen(T.Accent,u(2));g.DrawRectangle(edge,2,2,Width-5,Height-5);}
    }
}

internal static class TrayStyle
{
    internal static void Apply(ContextMenuStrip root,ToolStripItem home,ToolStripItem pause,ToolStripItem skin,ToolStripItem edit,ToolStripItem tricks,ToolStripItem rate,ToolStripItem motion,ToolStripItem apps,ToolStripItem mode,ToolStripItem sizing,ToolStripItem releases,List<Image> glyphs,params (ToolStripItem Item,string Icon)[] extra){
        foreach(var im in glyphs)im.Dispose();glyphs.Clear();
        root.ImageScalingSize=new Size(20,20);
        void Mark(ToolStripItem item,string code){
            var img=new Bitmap(32,32,PixelFormat.Format32bppPArgb);
            using var g=Graphics.FromImage(img);
            using var f=new Font("Segoe Fluent Icons",24,GraphicsUnit.Pixel);
            using var color=new SolidBrush(T.Ink);
            using var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(code,f,color,new Rectangle(0,0,32,32),format);item.Image=img;glyphs.Add(img);
        }
        using var identity=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        home.Image=identity?.ToBitmap()??Coats.Head(Coat.Black);glyphs.Add(home.Image);
        Mark(sizing,"\ue740");Mark(releases,"\ue895");
        Mark(pause,pause.Text=="Pause"?"\ue769":"\ue768");Mark(edit,"\ue790");Mark(skin,"\ue8d4");
        Mark(motion,"\ue916");Mark(tricks,"\ue734");Mark(apps,"\ue71d");Mark(rate,"\ue7f4");Mark(mode,"\ue793");
        foreach(var (item,code) in extra)Mark(item,code);
        foreach(ToolStripItem i in root.Items){
            if(i is ToolStripSeparator)continue;
            int py=Screen.FromPoint(Cursor.Position).WorkingArea.Height<650?4:7;
            i.Padding=new Padding(5,py,10,py);
            if(i is ToolStripMenuItem x&&x.HasDropDownItems){
                x.DropDown.ImageScalingSize=new(20,20);
                foreach(ToolStripItem a in x.DropDownItems)if(a is not ToolStripSeparator)a.Padding=new Padding(4,5,8,5);
            }
        }
    }
    internal static void Check(ContextMenuStrip menu,string dir){
        Directory.CreateDirectory(dir);_=menu.Handle;menu.PerformLayout();menu.Size=menu.GetPreferredSize(Size.Empty);
        using var image=new Bitmap(menu.Width,menu.Height);menu.DrawToBitmap(image,menu.ClientRectangle);
        image.Save(Path.Combine(dir,"Tray.png"),ImageFormat.Png);
        Console.WriteLine("Tray layout "+menu.Size);
    }
}
