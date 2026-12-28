using T=CatTheme;

// The operating system handles timing, placement and dismissal.
internal sealed class Hints:ToolTip {
    const TextFormatFlags Flags=TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|TextFormatFlags.NoPadding;
    internal Hints(){
        InitialDelay=410;ReshowDelay=110;AutoPopDelay=8200;
        OwnerDraw=true;UseFading=false;UseAnimation=false;
        Popup+=(_,e)=>{
            if(e.AssociatedControl is not Control c)return;
            var sz=TextRenderer.MeasureText(GetToolTip(c),c.Font,new Size(c.U(292),int.MaxValue),Flags);
            e.ToolTipSize=new(sz.Width+c.U(34),sz.Height+c.U(22));
        };
        Draw+=(_,e)=>{
            if(e.AssociatedControl is not Control c)return;
            var g=e.Graphics;
            g.Clear(T.Panel);
            using var rule=new Pen(T.Line);
            g.DrawRectangle(rule,0,0,e.Bounds.Width-1,e.Bounds.Height-1);
            using var accent=new SolidBrush(T.Accent);
            g.FillRectangle(accent,0,0,c.U(4),e.Bounds.Height);
            var label=Rectangle.Inflate(e.Bounds,-c.U(15),-c.U(9));label.X+=c.U(2);
            TextRenderer.DrawText(g,e.ToolTipText,c.Font,label,T.Ink,Flags|TextFormatFlags.VerticalCenter);
        };
    }
    internal void Describe(Control target,string hint){
        target.AccessibleDescription=hint;SetToolTip(target,hint);
    }
}
