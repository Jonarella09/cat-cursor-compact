using Microsoft.Win32;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// Shared by the tray and both short-lived tools. No theme timer in the overlay.
internal static class CatTheme
{
    static string Location=>Path.Combine(AppContext.BaseDirectory,"Theme.txt");
    public static string Mode{get;private set;}="System";
    public static bool Dark{get;private set;}
    static CatTheme(){Refresh();}
    public static event Action? Changed;
    public static bool Contrast=>SystemInformation.HighContrast;
    static Color C(int hex)=>Color.FromArgb(unchecked((int)0xff000000)|hex);
    public static Color Paper=>Contrast?SystemColors.Window:C(Dark?0x201e28:0xf6f4ed);
    public static Color Panel=>Contrast?SystemColors.Window:C(Dark?0x2c2936:0xfffefa);
    public static Color Ink=>Contrast?SystemColors.WindowText:C(Dark?0xfaf5ea:0x262330);
    public static Color Muted=>Contrast?SystemColors.WindowText:C(Dark?0xc2bdcc:0x65616b);
    public static Color Line=>Contrast?SystemColors.WindowText:C(Dark?0x484553:0xdfdcd4);
    public static Color Accent=>Contrast?SystemColors.Highlight:C(Dark?0x86dfc9:0x096653);
    public static Color AccentInk=>Contrast?SystemColors.HighlightText:C(Dark?0x122c28:0xffffff);
    public static Color Soft=>Contrast?SystemColors.Highlight:C(Dark?0x26463e:0xd9eee4);
    public static Color Coral=>C(Dark?0xff957d:0xf36b51);
    public static void Refresh(){
        string choice="System";bool dark=false;
        try{
            if(File.Exists(Location))choice=File.ReadAllText(Location).Trim();
            if(choice is not ("Light" or "Dark"))choice="System";
            dark=choice=="Dark"||choice=="System"&&Registry.GetValue(
             @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) is 0;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
        Set(choice,dark);
    }
    static void Set(string choice,bool value){
        if(Mode==choice&&Dark==value)return;
        Mode=choice;Dark=value;Changed?.Invoke();
    }
    internal static void Preview(bool night)=>Set(night?"Dark":"Light",night);
    internal static void Choose(string mode){
        string temp=Location+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,mode);File.Move(temp,Location,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
        Refresh();
    }
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(nint hwnd,int id,ref int state,int size);
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]internal static extern int SetWindowTheme(nint wnd,string name,string? sub);
    public static void Frame(Form f){
        if(f.IsDisposed)return;
        int night=Dark?1:0;
        if(f.IsHandleCreated)DwmSetWindowAttribute(f.Handle,20,ref night,4);
    }
    public static void Menu(ToolStrip m){
        m.BackColor=Panel;m.ForeColor=Ink;
        if(m.Renderer is not CatMenuRenderer)m.Renderer=new CatMenuRenderer();
        foreach(ToolStripItem i in m.Items){
            i.BackColor=Panel;i.ForeColor=Ink;
            if(i is ToolStripMenuItem item&&item.HasDropDownItems)Menu(item.DropDown);
        }
    }
}
internal sealed class CatMenuRenderer :ToolStripProfessionalRenderer
{
    public CatMenuRenderer(){RoundedEdges=false;}
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)=>e.Graphics.Clear(CatTheme.Panel);
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
        using var p=new Pen(CatTheme.Line);e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
    }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
        if(!e.Item.Selected||!e.Item.Enabled)return;
        var save=e.Graphics.Save();
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        int inset=Math.Max(3,e.Item.Height/8);
        Desk.Box(e.Graphics,new(inset,1,e.Item.Width-inset*2,e.Item.Height-3),CatTheme.Soft,Math.Max(4,inset*2));
        e.Graphics.Restore(save);
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
        e.TextColor=!e.Item.Enabled?CatTheme.Muted:e.Item.Selected?(CatTheme.Contrast?CatTheme.AccentInk:CatTheme.Accent):CatTheme.Ink;
        if(!e.Item.Enabled){TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,e.TextRectangle,CatTheme.Muted,e.TextFormat);return;}
        base.OnRenderItemText(e);
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
        using var p=new Pen(CatTheme.Line);e.Graphics.DrawLine(p,10,e.Item.Height/2,e.Item.Width-10,e.Item.Height/2);
    }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){
        e.ArrowColor=CatTheme.Muted;base.OnRenderArrow(e);
    }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e){
        Rectangle b=e.ImageRectangle;
        using var p=new Pen(CatTheme.Accent,Math.Max(2,b.Height*.13f)){StartCap=LineCap.Round,EndCap=LineCap.Round};
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        g.DrawLines(p,new PointF[]{new(b.X+b.Width*.14f,b.Y+b.Height*.52f),new(b.X+b.Width*.4f,b.Y+b.Height*.78f),new(b.X+b.Width*.87f,b.Y+b.Height*.21f)});
    }
}
