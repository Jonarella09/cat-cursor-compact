using System.Drawing.Drawing2D;
using static CatTheme;

internal enum StudioIcon { None, Brush, Erase, Pick, Undo, Redo, Left, Right, Plus, Minus, Mirror, Keys, Reset, Clear, Check, Menu, Paw, Fine, Mid, Wide }

internal static class StudioArt
{
    internal static Color Mix(Color a,Color b,int k)=>Color.FromArgb(
        (a.R*(100-k)+b.R*k)/100,(a.G*(100-k)+b.G*k)/100,(a.B*(100-k)+b.B*k)/100);
    internal static void Box(Graphics g,RectangleF r,float radius,Color fill,Color? edge=null,float width=1){
        using var path=new GraphicsPath();
        float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        if(d<=0)return;
        path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();
        using var brush=new SolidBrush(fill);g.FillPath(brush,path);
        if(edge.HasValue){using var pen=new Pen(edge.Value,width);g.DrawPath(pen,path);}
    }

    internal static void Icon(Graphics g,StudioIcon icon,float cx,float cy,float span,Color color){
        var state=g.Save();
        g.TranslateTransform(cx-span/2,cy-span/2);g.ScaleTransform(span/24,span/24);
        using var p=new Pen(color,2f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
        using var b=new SolidBrush(color);
        void Lines(params PointF[] a)=>g.DrawLines(p,a);
        switch(icon){
            case StudioIcon.Paw:
                g.FillEllipse(b,1,7,4.7f,6);g.FillEllipse(b,18.3f,7,4.7f,6);
                g.FillEllipse(b,6,2,5,6.5f);g.FillEllipse(b,13,2,5,6.5f);
                using(var pad=new GraphicsPath()){
                    pad.AddBezier(5,16,10,7,14,7,19,16);pad.AddBezier(19,16,22,22,16,22,12,20);
                    pad.AddBezier(12,20,8,22,2,22,5,16);g.FillPath(b,pad);
                }
                break;
            case StudioIcon.Erase:
                Lines(new(8,19),new(3,14),new(14,3),new(21,10),new(12,19),new(8,19),new(21,19));
                Lines(new(8,9),new(15,16));break;
            case StudioIcon.Brush:
                g.DrawBezier(p,8,13,13,6,19,1,21,3);g.DrawBezier(p,21,3,23,5,18,11,11,15);
                g.DrawBezier(p,11,15,10,11,4,12,4,17);g.DrawBezier(p,4,17,4,19,3,19,2,20);
                g.DrawBezier(p,2,20,7,21,12,20,11,15);break;
            case StudioIcon.Pick:
                Lines(new(12,8),new(4,16),new(3,21),new(8,20),new(16,12));
                Lines(new(10,6),new(18,14));Lines(new(13,8),new(18,3),new(21,6),new(16,11));break;
            case StudioIcon.Undo:case StudioIcon.Redo:
                if(icon==StudioIcon.Redo){g.TranslateTransform(24,0);g.ScaleTransform(-1,1);}
                Lines(new(9,4),new(3,10),new(9,16));g.DrawBezier(p,3,10,14,10,20,9,21,19);break;
            case StudioIcon.Left:case StudioIcon.Right:
                if(icon==StudioIcon.Left){g.TranslateTransform(24,0);g.ScaleTransform(-1,1);}
                g.DrawArc(p,2,7,20,10,29,278);Lines(new(17,5),new(21,9),new(16,11));break;
            case StudioIcon.Plus:case StudioIcon.Minus:
                g.DrawLine(p,5,12,19,12);if(icon==StudioIcon.Plus)g.DrawLine(p,12,5,12,19);break;
            case StudioIcon.Keys:
                g.DrawRectangle(p,1,5,22,14);for(int y=9;y<14;y+=3)for(int x=5;x<20;x+=3)g.FillEllipse(b,x-1,y-1,2,2);
                g.DrawLine(p,8,15.5f,16,15.5f);break;
            case StudioIcon.Check:Lines(new(4,12),new(10,18),new(20,6));break;
            case StudioIcon.Reset:g.DrawArc(p,4,4,16,16,210,305);Lines(new(4,3),new(4,9),new(10,9));break;
            case StudioIcon.Clear:Lines(new(5,7),new(7,21),new(17,21),new(19,7));g.DrawLine(p,3,6,21,6);g.DrawLine(p,9,3,15,3);break;
            case StudioIcon.Menu:Lines(new(5,9),new(12,16),new(19,9));break;
            case StudioIcon.Fine:case StudioIcon.Mid:case StudioIcon.Wide:
                int radius=icon==StudioIcon.Fine?3:icon==StudioIcon.Mid?5:8;
                g.FillEllipse(b,12-radius,12-radius,2*radius,2*radius);break;
        }
        g.Restore(state);
    }
}

internal sealed partial class CoatStudio
{
    // Keep native menu semantics, focus and keyboard navigation.
    // The extra column is painted only while the menu is open.
    sealed class InkMenuItem : ToolStripMenuItem
    {
        const int Diameter=18, Step=23, Inset=12;
        internal const int LabelLeft=34, ColumnWidth=Inset*2+4*Step+Diameter;
        readonly int[] colors;
        readonly float scale;

        internal InkMenuItem(string name,Pattern choice,bool selected,int dpi)
            :base(name.Replace("&","&&")){
            scale=dpi/96f;
            Padding=Padding.Empty;
            Checked=selected;
            colors=choice.Ink;
            AccessibleName=name;
            var parts=PartsFor(choice);
            AccessibleDescription=string.Join(", ",colors.Select((rgb,i)=>parts[i]+" #"+rgb.ToString("X6")));
        }

        internal RectangleF Chip(int i){
            float d=Diameter*scale;
            return new(Width-(Inset+Diameter+(4-i)*Step)*scale,(Height-d)*.5f,d,d);
        }

        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            var state=g.Save();
            Owner!.Renderer.DrawMenuItemBackground(new(g,this));
            // WinForms positions the label for its default item height. Center
            // all three columns on the actual row, including at larger DPI.
            int left=(int)Math.Round(LabelLeft*scale);
            var text=new Rectangle(left,0,Width-left-(int)Math.Round(ColumnWidth*scale),Height);
            Color foreground=Selected?(Contrast?AccentInk:Accent):Ink;
            TextRenderer.DrawText(g,AccessibleName,Font,text,foreground,TextFormatFlags.SingleLine|
                TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(Checked)StudioArt.Icon(g,StudioIcon.Check,17*scale,Height/2f,20*scale,Contrast?foreground:Accent);
            Color line=Contrast?foreground:Color.FromArgb(86,Ink);
            using var border=new Pen(line,scale);
            using var brush=new SolidBrush(Color.Empty);
            for(int i=0;i<colors.Length;i++){
                brush.Color=Hex(colors[i]);
                var circle=Chip(i);
                g.FillEllipse(brush,circle);
                g.DrawEllipse(border,circle);
            }
            g.Restore(state);
        }
    }
}

internal sealed class StudioButton:Button
{
    internal StudioIcon Symbol;
    internal bool Primary,Quiet,Chosen;
    internal Color? Swatch;
    internal Color[]? Preview;
    bool hover,down;
    internal StudioButton(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        Cursor=Cursors.Hand;TabStop=true;UseMnemonic=false;
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);down=true;Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);down=false;Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        float s=DeviceDpi/96f;
        bool high=Primary||Chosen;
        bool hot=Enabled&&(hover||down||Focused);
        var color=!Enabled?StudioArt.Mix(BackColor,Muted,70):high?AccentInk:Ink;
        var fill=high?Accent:Quiet?BackColor:CatTheme.Panel;
        if(hot)fill=StudioArt.Mix(fill,high?AccentInk:Accent,down?22:10);
        var edge=high?fill:hot?Accent:Quiet?fill:Line;
        float pad=Focused?3*s:s;
        var r=new RectangleF(pad,pad,Width-2*pad,Height-2*pad);
        if(Focused)StudioArt.Box(g,new(s,s,Width-2*s,Height-2*s),9*s,BackColor,Accent,1.75f*s);
        if(Swatch.HasValue&&Text.Length==0){
            float d=Math.Min(r.Width,r.Height)-6*s;
            var c=Swatch.Value;
            if(Chosen||hot){
                using var ring=new Pen(Accent,(Chosen?2:1)*s);
                g.DrawEllipse(ring,(Width-d)/2-2.5f*s,(Height-d)/2-2.5f*s,d+5*s,d+5*s);
            }
            using var brush=new SolidBrush(c);
            using var border=new Pen(Color.FromArgb(76,Ink),s);
            g.FillEllipse(brush,(Width-d)/2,(Height-d)/2,d,d);
            g.DrawEllipse(border,(Width-d)/2,(Height-d)/2,d,d);
            if(Chosen)StudioArt.Icon(g,StudioIcon.Check,Width/2f,Height/2f,d*.66f,
                (c.R*299+c.G*587+c.B*114)>145000?Color.Black:Color.White);
            return;
        }
        StudioArt.Box(g,r,7*s,fill,edge,s);
        var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|
            TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis;
        int gap=(int)Math.Round(6*s);
        int icon=Symbol!=StudioIcon.None||Swatch.HasValue?(int)Math.Round(19*s):0;
        int textWidth=Text.Length>0?TextRenderer.MeasureText(g,Text,Font,new Size(10000,1000),flags&~TextFormatFlags.EndEllipsis).Width:0;
        int x=(Width-icon-textWidth-(textWidth>0&&icon>0?gap:0))/2;
        x=Math.Max(gap,x);
        int right=Width-gap;
        if(Preview!=null){
            x=gap*2;
            foreach(var c in Preview){
                StudioArt.Box(g,new(x,Height/2f-8*s,13*s,16*s),3*s,c,Color.FromArgb(50,Ink),s);
                x+=(int)Math.Round(15*s);
            }
            x+=gap;
            StudioArt.Icon(g,StudioIcon.Menu,Width-gap*3,Height/2f,17*s,color);right-=gap*4;
        }else if(icon!=0){
            if(Swatch.HasValue)StudioArt.Box(g,new(x,(Height-icon)/2f,icon,icon),4*s,Swatch.Value,Color.FromArgb(64,Ink),s);
            else StudioArt.Icon(g,Symbol,x+icon*.5f,Height*.5f,icon,color);
            x+=icon+gap;
        }
        if(Text.Length>0)TextRenderer.DrawText(g,Text,Font,new Rectangle(x,0,Math.Max(1,right-x),Height),color,flags);
    }
}

internal sealed class StudioSurface:Control
{
    internal StudioSurface(){
        SetStyle(ControlStyles.Selectable|ControlStyles.ResizeRedraw|ControlStyles.UserPaint|
            ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        TabStop=true;
    }
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        if(Focused&&ShowFocusCues){
            using var p=new Pen(Accent,Math.Max(1,DeviceDpi/48f)){DashStyle=DashStyle.Dot};
            e.Graphics.DrawRectangle(p,2,2,Width-5,Height-5);
        }
    }
}

internal sealed class StudioToggle:CheckBox
{
    internal StudioToggle(){
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        Cursor=Cursors.Hand;TabStop=true;
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;float s=DeviceDpi/96f;g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(BackColor);
        float h=20*s,w=36*s,x=4*s,y=(Height-h)/2;
        StudioArt.Box(g,new(x,y,w,h),h/2,Checked?Accent:Muted);
        using var brush=new SolidBrush(Checked?AccentInk:CatTheme.Panel);
        g.FillEllipse(brush,x+(Checked?w-h:0)+3*s,y+3*s,14*s,14*s);
        var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(48*s),0,Width-(int)(49*s),Height),Ink,flags);
        if(Focused)StudioArt.Box(g,new(s,s,Width-2*s,Height-2*s),6*s,Color.Transparent,Accent,1.5f*s);
    }
}
