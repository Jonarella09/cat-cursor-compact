using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using static CatTheme;
using static StudioIcon;

// All preview, undo and drawing resources belong to the short-lived studio process.
internal sealed partial class CoatStudio:Form
{
    static Color Hex(int c)=>Color.FromArgb(unchecked((int)0xff000000)|c);
    Atlas? bank;
    readonly ModelView model=new();
    Pattern? draft;
    bool spatial=true;
    double yaw=33.75,pitch=22,initialYaw,initialPitch;
    readonly StudioButton view,modelTab,cursorTab,fillPart,viewsMenu;
    bool splitTabs;
    internal bool DrawForTest(Control c)=>splitTabs?c!=view:c!=modelTab&&c!=cursorTab;
    internal void ShowSample(Coat id,bool model){
        design=saved=Pattern.Default(id);cut=0;upper=false;UpdateDesign();SwitchView(model);
    }
    Pattern Current=>draft??design;
    readonly Bitmap image=new(180,180,PixelFormat.Format32bppPArgb);
    readonly Stack<Sheet> undo=new(),redo=new();
    readonly ToolTip hints=new(){InitialDelay=400,ReshowDelay=100,AutoPopDelay=9000};
    readonly StudioButton[] chips=new StudioButton[5],sizes=new StudioButton[3],poses=new StudioButton[3],
        tools=new StudioButton[3],tones=new StudioButton[8];
    readonly Label[] names=new Label[5];
    readonly StudioButton select,blank,undoBtn,redoBtn,swatch,save,help,reset,clear,left,right,zoomOut,zoomIn,fit,palette;
    readonly StudioToggle preview,mirror;
    readonly Label title,status,coatTitle,markTitle,sizeTitle,dirty,angle;
    readonly StudioSurface stage=new(),rail=new();
    readonly Panel side=new(),divider=new(),logo=new();
    readonly Font bold=new("Segoe UI",10,FontStyle.Bold),small=new("Segoe UI",9.5f),
        large=new("Segoe UI",18,FontStyle.Bold),section=new("Segoe UI",12,FontStyle.Bold);
    readonly nint parent;
    readonly uint parentId;
    readonly Pattern initial;
    Pattern design,saved;
    StudioPlayground? playground;
    int paint=0xd46b3b,size=1,heading=6,pose,tool,zoom=100;
    bool changed,committed,stroking,turning,panning,drawing,ready;
    int turnFrom;
    Rectangle picture;
    Point previous,grab,pan,panFrom;
    Point? cursor;
    internal Pattern Design=>design;
    int Radius=>size switch{0=>2,1=>5,_=>10};
    static readonly int[] Colors=[0x25212c,0x764831,0xd46b3b,0xffab49,0xfff5de,0xe987a3,0x8873b6,0x4e9d96];
    static readonly string[] PatchNames=["Base","Patch","Accent","Eyes","Edge"], StripeNames=["Base","Stripe","Seam","Eyes","Edge"];
    static readonly string[] ToraNames=["Saddle","Bib","Details","Eyes","Edge"];
    static string[] PartsFor(Pattern p)=>p.Base==Coat.Tora?ToraNames:p.BuiltIn?StripeNames:PatchNames;
    string[] Parts=>PartsFor(design);
    internal static int Open(nint owner){
        Application.EnableVisualStyles();
        using var single=new Mutex(true,@"Local\CatCursorStudio_68F90817",out var first);
        if(!first)return 0;
        using var dialog=new CoatStudio(owner);
        dialog.Shown+=(_,_)=>dialog.OpenRecovery();
        Application.Run(dialog);return 0;
    }

    internal CoatStudio(nint owner,bool sample=false)
    {
        parent=owner;
        if(parent!=0)ForegroundWatch.GetWindowThreadProcessId(parent,out parentId);
        initial=saved=design=sample?Pattern.Default(Coat.Calico):Pattern.OpeningCoat(Preferences.Load().ActiveCoat);
        cut=design.Marks.Length;
        Text=BuildInfo.StudioTitle;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode=AutoScaleMode.None;
        Font=new Font("Segoe UI",10);
        StartPosition=FormStartPosition.CenterScreen;
        DoubleBuffered=true;KeyPreview=true;
        SuspendLayout();
        var wa=Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize=SizeFromClientSize(new(D(688),D(456)));
        ClientSize=new(Math.Min(wa.Width-D(36),D(1104)),Math.Min(wa.Height-D(64),D(744)));
        Control area=this;
        Label Label(string text,Font? font=null){
            var l=new Label{Text=text,Font=font??Font,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            area.Controls.Add(l);return l;
        }
        void Tip(Control c,string tip){c.AccessibleName=tip;hints.SetToolTip(c,tip);}
        StudioButton Btn(string caption,Action run,string tip,StudioIcon symbol=StudioIcon.None,bool quiet=false){
            var b=new StudioButton{Text=caption,Symbol=symbol,Quiet=quiet};
            b.Click+=(_,_)=>run();Tip(b,tip);area.Controls.Add(b);return b;
        }
        StudioToggle Toggle(string caption,string tip){
            var t=new StudioToggle{Text=caption};Tip(t,tip);area.Controls.Add(t);return t;
        }
        Controls.Add(logo);
        logo.Paint+=(_,e)=>{
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            StudioArt.Icon(g,Paw,logo.Width/2f,logo.Height/2f,logo.Height,Coral);
        };
        title=Label("Coat Studio",large);
        dirty=Label("",small);
        undoBtn=Btn("Undo",()=>History(false),"Undo   Ctrl+Z",Undo,true);
        redoBtn=Btn("Redo",()=>History(true),"Redo   Ctrl+Y",Redo,true);
        status=Label("",small);
        walk=Btn("Play walk",ToggleWalk,"Preview the 28 walking frames   W\nPause and step with comma or period.");
        walkClock.Tick+=(_,_)=>AdvanceWalk(1);
        recoveryClock.Tick+=(_,_)=>FlushRecovery();
        status.TextChanged+=(_,_)=>hints.SetToolTip(status,status.Text);
        preview=Toggle("Desktop preview","Desktop preview   P\nWatch your unsaved coat roam in the corner of your desktop.");
        preview.CheckedChanged+=(_,_)=>{
            if(preview.Checked)playground??=new StudioPlayground(this);
            try{playground?.ShowPreview(preview.Checked,design);}
            catch(Exception){preview.Checked=false;status.Text="Desktop preview could not start. You can still paint and save.";}
        };
        save=Btn("Save and apply",Commit,"Save and apply My cat   Ctrl+S",Check);
        save.Primary=true;save.Font=bold;
        string[] views=["Stand","Step","Nap"];
        for(int i=0;i<3;i++){
            int n=i;
            poses[i]=Btn(views[i],()=>Pose(n),views[i]+"   "+(i+1));
        }
        modelTab=Btn("3D",()=>SwitchView(true),"Orbit the 3D model   V");
        cursorTab=Btn("Exact cursor",()=>SwitchView(false),"Check the actual cursor artwork   V");
        view=Btn("3D view",ViewMenu,"3D model or exact cursor view   V",StudioIcon.Menu);
        zoomOut=Btn("",()=>Zoom(-25),"Zoom out   −",Minus);
        fit=Btn("100%",()=>Zoom(100-zoom),"Fit cat in view   0");
        zoomIn=Btn("",()=>Zoom(25),"Zoom in   +",Plus);
        Controls.Add(stage);
        ConfigureStage();
        left=Btn("",()=>Turn(-4),"Turn left   Left arrow",StudioIcon.Left);
        right=Btn("",()=>Turn(4),"Turn right   Right arrow",StudioIcon.Right);
        Controls.Add(rail);
        viewsMenu=Btn("Views",ShowViews,"Choose a camera angle   G",StudioIcon.Menu);
        angle=Label("",bold);angle.TextAlign=ContentAlignment.MiddleCenter;
        Controls.Add(side);area=side;
        coatTitle=Label("Coat pattern",section);
        blank=Btn("Blank coat",Blank,"Start with a plain coat and remove strokes. Undo to restore.",Reset,true);
        select=Btn("",ChooseTemplate,"Choose a pattern and keep your strokes");
        for(int i=0;i<5;i++){
            int n=i;
            chips[i]=Btn("",()=>Change(n),Parts[i]+" color");
            names[i]=Label(Parts[i],small);names[i].TextAlign=ContentAlignment.MiddleCenter;
        }
        side.Controls.Add(divider);
        markTitle=Label("Markings",section);
        layers=Btn("Layers",ShowLayers,"Choose a layer, swap, merge or clear marks   L\nSave and apply combines both layers.",StudioIcon.Menu);
        regions=Btn("All parts",ChooseRegion,"Limit the brush, stamps and fills to a region   R",StudioIcon.Menu);
        stamps=Btn("Stamps",ShowStamps,"Add markings with the brush color   T",StudioIcon.Menu);
        photo=Btn("Use photo",FromPhoto,"Suggest coat colors and markings from a local photo   H");
        fillPart=Btn("Fill part",ShowParts,"Fill a whole body part with the brush color   F",StudioIcon.Menu);
        mirror=Toggle("Mirror","Mirror strokes on the other side of the cat   M");
        tools[0]=Btn("Brush",()=>Tool(0),"Brush   B",StudioIcon.Brush);
        tools[1]=Btn("Erase",()=>Tool(1),"Erase to the coat pattern   E",Erase);
        tools[2]=Btn("Pick",()=>Tool(2),"Pick a color from the cat   I",Pick);
        tipStyle=Btn("Round brush",ChooseTip,"Set the brush or eraser style   J",StudioIcon.Menu);
        swatch=Btn("",()=>Change(-1),"Choose a custom brush color   C");
        for(int i=0;i<8;i++){
            int n=i;
            tones[n]=Btn("",()=>SetPaint(Colors[n]),"Paint with #"+Colors[n].ToString("X6"));
            tones[n].Swatch=Hex(Colors[n]);
        }
        sizeTitle=Label("Size",bold);
        for(int i=0;i<3;i++){
            int n=i;
            string name=new[]{"Fine","Mid","Wide"}[i];
            sizes[i]=Btn(name,()=>SetSize(n),name+" brush   [ and ] change size",new[]{Fine,Mid,Wide}[i]);
        }
        palette=Btn("Palettes",Palettes,"Recolor this pattern and keep your strokes",Paw);
        clear=Btn("Clear layer",ClearLayer,"Clear this layer within the selected region",Clear,true);
        reset=Btn("Start over",()=>Edit(initial),"Restore the coat you opened",Reset,true);
        help=Btn("Shortcuts",Shortcuts,"Show keyboard shortcuts   F1",StudioIcon.Keys,true);
        FormClosing+=(_,e)=>{
            if(e.CloseReason==CloseReason.UserClosing&&!committed&&changed&&!sample&&
               MessageBox.Show(this,"Discard your changes to My cat?","Coat Studio",MessageBoxButtons.YesNo,
                   MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)e.Cancel=true;
        };
        FormClosed+=(_,e)=>{
            if(e.CloseReason==CloseReason.UserClosing||committed||!changed)ClearRecovery();
            else FlushRecovery();
        };
        Activated+=(_,_)=>CatTheme.Refresh();
        HandleCreated+=(_,_)=>Frame(this);
        CatTheme.Changed+=Theme;
        DpiChanged+=(_,_)=>{MinimumSize=SizeFromClientSize(new(D(688),D(456)));PerformLayout();};
        ready=true;Theme();ResumeLayout(true);UpdateDesign();Tool(0);SetSize(size);Pose(0);Zoom(0);
    }
    internal void PreviewOn()=>preview.Checked=true;
    internal void PreviewOff()=>preview.Checked=false;
    int D(int value)=>(int)Math.Round(value*DeviceDpi/96d);

    void Theme(){
        BackColor=Paper;ForeColor=Ink;side.BackColor=CatTheme.Panel;divider.BackColor=Line;
        foreach(var l in names.Append(status).Append(dirty))l.ForeColor=Muted;
        stage.BackColor=Contrast?Paper:StudioArt.Mix(Paper,Soft,Dark?48:64);
        Frame(this);Invalidate(true);
    }
    protected override void OnLayout(LayoutEventArgs e){
        base.OnLayout(e);if(!ready)return;
        int w=(int)Math.Round(ClientSize.Width*96d/DeviceDpi),h=(int)Math.Round(ClientSize.Height*96d/DeviceDpi);
        bool narrow=w<838;
        int head=h<550?56:72,sideWidth=Math.Clamp(w*36/100,306,374),work=w-sideWidth;
        int gap=narrow?12:22,bar=h<550?44:56,foot=h<550?40:50;
        void At(Control c,int x,int y,int width,int height){
            c.SetBounds(D(x),D(y),D(x+width)-D(x),D(y+height)-D(y));
        }
        At(logo,gap,(head-32)/2,32,32);
        At(title,gap+39,0,150,head);
        int rightEdge=w-gap;
        At(save,rightEdge-166,(head-42)/2,166,42);
        At(preview,rightEdge-355,(head-40)/2,175,40);
        int bw=narrow?40:85;
        undoBtn.Text=narrow?"":"Undo";redoBtn.Text=narrow?"":"Redo";
        At(redoBtn,rightEdge-375-bw,(head-38)/2,bw,38);
        At(undoBtn,rightEdge-375-bw*2,(head-38)/2,bw,38);
        dirty.Visible=w>=900;dirty.Text=w>=900?(changed?"Unsaved":""):"";
        At(dirty,gap+193,0,Math.Max(1,rightEdge-575-gap-bw*2),head);
        splitTabs=work-2*gap>=552;
        int viewWidth=splitTabs?183:work-2*gap>=492?118:62;
        int dz=Math.Min(80,(work-2*gap-148-viewWidth)/3);
        modelTab.Visible=cursorTab.Visible=splitTabs;view.Visible=!splitTabs;
        if(splitTabs){
            At(modelTab,gap+3*dz+10,head+(bar-34)/2,50,34);
            At(cursorTab,gap+3*dz+64,head+(bar-34)/2,114,34);
            Mark(modelTab,spatial);Mark(cursorTab,!spatial);
        }else At(view,gap+3*dz+4,head+(bar-34)/2,viewWidth,34);
        view.Text=spatial?(viewWidth>80?"3D view":"3D"):(viewWidth>80?"Cursor view":"2D");
        for(int i=0;i<3;i++)At(poses[i],gap+i*dz+(i>0&&dz<60?5:0),head+(bar-34)/2,dz-3+(dz>=60?0:i==0?5:i==2?-5:0),34);
        At(zoomOut,work-gap-137,head+(bar-34)/2,35,34);
        At(fit,work-gap-100,head+(bar-34)/2,63,34);
        At(zoomIn,work-gap-35,head+(bar-34)/2,35,34);
        At(stage,gap,head+bar,work-2*gap,h-head-2*bar-foot);
        int y=h-foot-bar+(bar-36)/2;
        At(left,gap,y,44,36);
        At(rail,gap+54,y,work-2*gap-268,36);
        At(right,work-gap-200,y,44,36);
        At(angle,work-gap-155,y,57,36);
        At(viewsMenu,work-gap-92,y,92,36);
        At(status,gap,h-foot,work-2*gap-116,foot);
        At(walk,work-gap-108,h-foot+(foot-34)/2,108,34);
        int pad=sideWidth<330?14:22,sw=sideWidth-2*pad;
        At(side,work,head,sideWidth,h-head);
        int tall=h-head;
        int content=Math.Min(668,tall);
        int Y(int value)=>value*content/615;
        void Row(Control c,int x,int top,int width,int height)=>At(c,x+pad,Y(top),width,Y(top+height)-Y(top));
        Row(coatTitle,0,9,sw-125,38);
        Row(blank,sw-124,9,124,38);
        Row(select,0,51,sw,45);
        int step=sw/5;
        for(int i=0;i<5;i++){
            Row(chips[i],step*i,102,step,51);
            Row(names[i],step*i,153,step,27);
        }
        Row(palette,0,187,sw/2-3,38);
        Row(photo,sw/2+3,187,sw/2-3,38);
        Row(divider,0,234,sw,2);
        Row(markTitle,0,241,sw-210,40);
        markTitle.Text=sw<310?"Paint":"Markings";
        Row(fillPart,sw-207,242,98,38);
        Row(mirror,sw-102,241,102,40);
        int third=(sw+6)/3;
        for(int i=0;i<3;i++)Row(tools[i],third*i,286,third-6,42);
        Row(layers,0,333,sw/2-3,39);
        Row(regions,sw/2+3,333,sw/2-3,39);
        Row(tipStyle,0,377,sw-132,42);
        Row(swatch,sw-126,377,126,42);
        for(int i=0;i<8;i++)Row(tones[i],sw*i/8,421,sw*(i+1)/8-sw*i/8,42);
        Row(sizeTitle,0,469,44,40);
        for(int i=0;i<3;i++){
            int piece=(sw-42)/3;
            Row(sizes[i],46+piece*i,469,piece-4,40);
        }
        Row(stamps,0,516,sw/2-3,40);
        Row(clear,sw/2+3,516,sw/2-3,40);
        Row(reset,0,562,sw/2,38);
        Row(help,sw/2+4,562,sw/2-4,38);
        Place();
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);if(!ready)return;
        using var line=new Pen(Line);
        e.Graphics.DrawLine(line,0,side.Top-1,ClientSize.Width,side.Top-1);
        e.Graphics.DrawLine(line,side.Left-1,side.Top,side.Left-1,ClientSize.Height);
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            walkClock.Dispose();recoveryClock.Dispose();
            CatTheme.Changed-=Theme;playground?.Dispose();hints.Dispose();image.Dispose();bank?.Dispose();model.Dispose();PhotoSample.Forget();
            bold.Dispose();small.Dispose();large.Dispose();section.Dispose();
        }
        base.Dispose(disposing);
    }
}
