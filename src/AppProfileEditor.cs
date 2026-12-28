using T=CatTheme;

// Edits stay in this modal window until Save. The picker writes visibility and
// profile together, so canceling or failing a write never changes the running app.
internal sealed class AppProfileEditor:Form
{
    readonly AppEntry app;
    readonly ComboBox normal,menu,rate,typing,motion,dot,coat,style;
    readonly OptionRow fullscreen,hide;
    static readonly int[] rates=[60,72,120,144];
    readonly List<ComboBox> fields=[];
    internal AppProfileEditor(AppEntry app,AppProfile current,bool hidden,bool shared)
    {
        this.app=app;
        Text="Edit app profile";
        ShowInTaskbar=false;ShowIcon=false;MinimizeBox=MaximizeBox=false;
        FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;
        BackColor=T.Paper;ForeColor=T.Ink;DoubleBuffered=true;
        SuspendLayout();
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Segoe UI",10.5f);
        ClientSize=new(534,522);
        ComboBox Field(string name,IEnumerable<string> choices)
        {
            int x=24+250*(fields.Count%2),y=91+63*(fields.Count/2);
            var box=new ComboBox{AccessibleName=name,DropDownStyle=ComboBoxStyle.DropDownList,
                FlatStyle=FlatStyle.Flat,BackColor=T.Panel,ForeColor=T.Ink,MaxDropDownItems=10,
                IntegralHeight=true,Cursor=Cursors.Hand,TabIndex=fields.Count};
            box.Items.Add("Use global setting");
            foreach(var value in choices)box.Items.Add(value);
            box.SetBounds(x,y+24,235,30);
            Controls.Add(box);fields.Add(box);
            return box;
        }
        var sizes=Enumerable.Range(CursorSizes.Min,CursorSizes.Max-CursorSizes.Min+1).Select(n=>n+"%");
        normal=Field("Set cat size",sizes);
        menu=Field("Set menu size",sizes);
        rate=Field("Limit animation rate",rates.Select(n=>n+" Hz"));
        motion=Field("Reduce motion",["Reduce motion","Keep full motion"]);
        typing=Field("Hide while typing",["Hide while typing","Show while typing"]);
        dot=Field("Choose a pointer",["Show cursor dot","Keep Windows pointer"]);
        coat=Field("Use a coat",Coats.All.Select(id=>Coats.For(id).Name));
        style=Field("Choose a personality",PersonalityOptions.Names);
        fullscreen=new OptionRow("Hide in full screen","Restore the Windows pointer even with the global rule off.")
            {TabIndex=fields.Count};
        fullscreen.SetBounds(24,344,485,54);Controls.Add(fullscreen);
        hide=new OptionRow(shared?"Manage visibility under Hidden":"Hide the cat in this app",
            shared?"Remove the shared .exe rule to show the cat here.":"Hide in every window and keep this profile for later.")
            {Checked=hidden||shared,Enabled=!shared,TabIndex=fields.Count+1};
        hide.SetBounds(24,398,485,54);Controls.Add(hide);
        var reset=new DeskButton("Reset profile",()=>LoadValues(default)){TabIndex=fields.Count+2};
        var cancel=new DeskButton("Cancel",()=>DialogResult=DialogResult.Cancel){Quiet=true,TabIndex=fields.Count+3};
        var save=new DeskButton("Save profile",()=>DialogResult=DialogResult.OK){Primary=true,TabIndex=fields.Count+4};
        reset.SetBounds(21,464,148,44);cancel.SetBounds(257,464,106,44);save.SetBounds(365,464,148,44);
        Controls.AddRange([reset,cancel,save]);AcceptButton=save;CancelButton=cancel;
        LoadValues(current);
        ResumeLayout(true);
        Shown+=(_,_)=>T.Frame(this);
    }
    internal void LoadValues(AppProfile values)
    {
        static int SizeIndex(int? n)=>n.HasValue?n.Value-CursorSizes.Min+1:0;
        static int Choice(bool? b)=>b switch{true=>1,false=>2,null=>0};
        normal.SelectedIndex=SizeIndex(values.NormalSize);
        menu.SelectedIndex=SizeIndex(values.MenuSize);
        rate.SelectedIndex=Array.IndexOf(rates,values.FrameCap??0)+1;
        typing.SelectedIndex=Choice(values.HideWhileTyping);
        motion.SelectedIndex=Choice(values.ReducedMotion);
        dot.SelectedIndex=Choice(values.CursorDot);
        coat.SelectedIndex=values.Skin is Coat id?Array.IndexOf(Coats.All,id)+1:0;
        style.SelectedIndex=values.Style+1??0;
        fullscreen.Checked=values.HideFullscreen;
    }
    internal bool HideApp=>hide.Checked;
    internal AppProfile Values
    {
        get{
            static int? SizeOf(ComboBox b)=>b.SelectedIndex>0?CursorSizes.Min+b.SelectedIndex-1:null;
            static bool? Choice(ComboBox b)=>b.SelectedIndex switch{1=>true,2=>false,_=>null};
            return new(SizeOf(normal),SizeOf(menu),rate.SelectedIndex>0?rates[rate.SelectedIndex-1]:null,
                Choice(typing),Choice(motion),Choice(dot),coat.SelectedIndex>0?Coats.All[coat.SelectedIndex-1]:null,
                style.SelectedIndex>0?style.SelectedIndex-1:null,fullscreen.Checked);
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int U(int n)=>Desk.U(this,n);
        var g=e.Graphics;
        using var title=Desk.Typeface(this,23,true);
        using var label=Desk.Typeface(this,14,true);
        using var note=Desk.Typeface(this,13);
        Desk.Text(g,app.Name,title,new(U(24),U(13),ClientSize.Width-U(48),U(35)),T.Ink);
        string scope=app.Id.StartsWith("app:",StringComparison.OrdinalIgnoreCase)
            ?"Apply to this package only  ·  "+app.Id[4..]:"Apply to every app named "+app.Exe;
        Desk.Text(g,scope,note,new(U(24),U(48),ClientSize.Width-U(48),U(23)),T.Muted);
        using var line=new Pen(T.Line);
        g.DrawLine(line,U(24),U(80),ClientSize.Width-U(24),U(80));
        foreach(var field in fields)
            Desk.Text(g,field.AccessibleName!,label,new(field.Left,field.Top-U(25),field.Width,U(22)),T.Ink);
    }
}