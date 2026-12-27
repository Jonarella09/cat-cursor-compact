using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using T=CatTheme;

// Runs only while settings are open. The overlay owns state and persistence.
// Use a scalar command/reply so opening two tools cannot replace unrelated preferences.
internal sealed class CatCenter:Form
{
    internal const int Jump=0x8000+90;
    [DllImport("user32.dll",ExactSpelling=true)]static extern nint SendMessageTimeoutW(nint hwnd,int msg,nint w,nint l,uint flags,uint ms,out nint value);
    readonly nint owner;
    readonly bool preview;
    readonly CanvasPanel rail=new(),gallery=new(),motion=new();
    readonly CatScene scene=new();
    readonly Dictionary<Coat,DeskButton> choices=new();
    readonly Dictionary<int,OptionRow> switches=new();
    readonly OptionRow startup;
    readonly Dictionary<int,DeskButton> selectors=new();
    readonly DeskButton[] nav=new DeskButton[5];
    SizePage? sizes;
    ReleasePage? releases;
    readonly DeskButton studio,theme,pause,play,dotColor;
    readonly ToolTip tips=new(){InitialDelay=430,AutoPopDelay=5200};
    readonly System.Windows.Forms.Timer poll=new(){Interval=850};
    readonly Icon? appIcon;
    int page=-1,state,rate;
    long saved;
    bool ready,readingStartup;
    AppPicker? picker;
    static readonly string[] rest=["Automatic","Stay seated","Nap sooner"],timings=["Classic","Midpoint","Late"],modes=["System","Light","Dark"];
    static readonly int[] hz=[60,72,120,144];
    int U(double value)=>(int)Math.Round(value*DeviceDpi/96);
    bool Flag(int n)=>(state&(1<<n))!=0;
    Coat Skin=>(Coat)(state>>16&31);
    int Cap=>state>>21&255;
    internal CatCenter(nint parent,int initial,bool sample=false){
        preview=sample;owner=parent;
        appIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);Icon=appIcon;
        Text=BuildInfo.Product;KeyPreview=true;DoubleBuffered=true;
        AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Segoe UI",10f);
        Controls.AddRange([rail,gallery,motion]);gallery.Controls.Add(scene);
        gallery.AutoScroll=motion.AutoScroll=true;
        DeskButton Button(Control parent,string title,Action action,string icon=""){
            var b=new DeskButton(title,action,icon);parent.Controls.Add(b);return b;
        }
        string[] titles=["Coats","Movement","App rules","Cat size","Updates"],icons=["\ue8d4","\ue916","\ue71d","\ue740","\ue895"];
        for(int j=0;j<nav.Length;j++){
            int z=j;
            var b=nav[j]=Button(rail,titles[j],()=>Go(z),icons[j]);b.Quiet=true;
            tips.SetToolTip(b,titles[j]+"   Ctrl+"+(j+1));
        }
        studio=Button(rail,"Coat Studio",()=>Send(3),"\ue790");studio.EndGlyph="\ue8a7";studio.Quiet=true;
        tips.SetToolTip(studio,"Paint a coat in a separate window   Ctrl+E");
        theme=Button(rail,"Theme",ThemeMenu,"\ue793");theme.EndGlyph="\ue70d";theme.Quiet=true;
        pause=Button(rail,"Pause",()=>Send(1),"\ue769");
        play=Button(gallery,"Try a trick",TrickMenu,"\ue768");play.Primary=true;
        dotColor=Button(gallery,"Dot color",PickDot);
        int savedDot=preview?0:Query(OptionalDot.Read);
        ShowDot(savedDot==0?OptionalDot.Default:savedDot-1);
        foreach(var c in Coats.All.Append(Coat.Custom)){
            var b=Button(gallery,Coats.For(c).Name,()=>{bool same=Skin==c;Send(4,(int)c);if(same&&Skin==c)scene.Replay();});b.Tile=true;
            b.Portrait=Coats.Head(c);choices.Add(c,b);
        }
        void Option(int op,string title,string detail){
            var b=new OptionRow(title,detail,()=>Send(op));motion.Controls.Add(b);switches.Add(op,b);
        }
        void Pick(int op,string title,string[] labels){
            var b=new DeskButton(title,()=>Popup(selectors[op],labels,i=>Send(op,i),Selection(op)));
            b.EndGlyph="\ue70d";b.AccessibleDescription=title;motion.Controls.Add(b);selectors.Add(op,b);
        }
        Pick(5,"Frame limit",hz.Select(x=>x+" Hz").ToArray());
        Pick(7,"Input timing",timings);Pick(12,"At rest",rest);
        Option(6,"Sync to monitor","Follow the display under the pointer.");
        Option(2,"Cursor dot","Mark the exact click point.");
        Option(9,"Longer stride","Extend the paws during a sprint.");
        Option(8,"Look ahead","Let eyes, ears and tail follow turns.");
        Option(11,"Scroll rolls","Tumble when the wheel turns.");
        Option(10,"Busy animation","React to the Windows wait cursor.");
        Option(21,"Occasional reactions","Hearts, quiet mews and happy turns.");
        Option(15,"Mouse gestures","Stroke to purr. Shake to tumble.");
        Option(13,"Fade after a nap","Fade until you move the mouse.");
        Option(14,"Windows composition","Use the compact desktop overlay.");
        startup=new OptionRow("Start with Windows","Open Cat Cursor when you sign in.");
        // UI Automation can change a CheckBox without raising Click.
        startup.CheckedChanged+=(_,_)=>{if(!readingStartup&&!preview)SetStartup(startup.Checked);};
        tips.SetToolTip(startup,"Starts for your Windows account. Windows Settings → Apps → Startup can also disable it.");
        motion.Controls.Add(startup);
        rail.Paint+=PaintRail;gallery.Paint+=PaintGallery;motion.Paint+=PaintMotion;
        rail.TabIndex=0;gallery.TabIndex=1;motion.TabIndex=2;
        if(preview){state=(1<<29)|(144<<21)|((int)Coat.Tora<<16)|0x1ffa|(1<<30);rate=14397;}
        ready=true;SizeForScreen(true);Palette();Go(initial);
        Shown+=(_,_)=>{T.Frame(this);if(!preview){RefreshState();poll.Start();}};
        Activated+=(_,_)=>{if(!preview&&ready){T.Refresh();RefreshState();if(page==1)RefreshStartup();}};
        poll.Tick+=(_,_)=>{if(WindowState!=FormWindowState.Minimized){T.Refresh();RefreshState();}};
        T.Changed+=Palette;
    }
    int Selection(int op)=>op==5?Array.IndexOf(hz,Cap):op==7?state>>12&3:state>>14&3;
    void Popup(Control anchor,string[] labels,Action<int> select,int chosen=-1){
        var m=new ContextMenuStrip{Font=Font};
        for(int i=0;i<labels.Length;i++){int k=i;
            var option=new ToolStripMenuItem(labels[i]){Checked=i==chosen,Padding=new(6,6,12,6)};
            option.Click+=(_,_)=>select(k);m.Items.Add(option);
        }
        m.Closed+=(_,_)=>{if(!IsDisposed&&IsHandleCreated)BeginInvoke(m.Dispose);else m.Dispose();};
        T.Menu(m);m.Show(anchor,new Point(0,anchor.Height));
    }
    void ShowDot(int rgb){
        dotColor.ColorChip=rgb;dotColor.Invalidate();
        dotColor.AccessibleName="Dot color #"+rgb.ToString("X6");
        tips.SetToolTip(dotColor,"Pointer color #"+rgb.ToString("X6")+". Original coral is #FF5132.");
        scene.SetDot(rgb);
    }
    void PickDot(){
        int old=dotColor.ColorChip;
        var selected=CatColors.Choose(this,old,"Dot color",ShowDot);
        if(selected is not int rgb||rgb==old){ShowDot(old);return;}
        if(!preview&&Query(OptionalDot.Set,rgb)!=rgb+1){
            ShowDot(old);MessageBox.Show(this,"Windows couldn’t apply this color. The old dot is still selected.","Dot color");return;
        }
        ShowDot(rgb);
    }
    void ThemeMenu()=>Popup(theme,["Use Windows setting","Light","Dark"],i=>{
        try{if(preview)T.Preview(i==2);else{T.Choose(modes[i]);Send(17);}}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Could not save theme");}
    },Array.IndexOf(modes,T.Mode));
    void TrickMenu()=>Popup(play,["Purr and turn","Spin and fall","Preview loading","Floating hearts","Silent mew"],i=>Send(16,i));
    int Query(int op,int arg=0){
        if(preview||owner==0)return op switch{CursorSizes.Read=>CursorSizes.Default.Packed,CursorSizes.Set or CursorSizes.Preview or CursorSizes.MenuPreview=>arg,18=>rate,_=>state};
        return SendMessageTimeoutW(owner,Overlay.SettingsMessage,op,arg,2,op is CursorSizes.Preview or CursorSizes.MenuPreview?40u:800u,out nint v)!=0?(int)v:0;
    }
    void Send(int op,int arg=0){
        int value=Query(op,arg);if(value!=0)UpdateState(value,Query(18));
    }
    void RefreshStartup(){
        if(preview)return;
        readingStartup=true;
        try{
            startup.Checked=WindowsStartup.User.Get()?.Is(WindowsStartup.Executable)==true;
            startup.Enabled=true;
            startup.AccessibleDescription="Open Cat Cursor when you sign in.";
        }catch(Exception e)when(WindowsStartup.Recoverable(e)){
            startup.Enabled=false;
            startup.AccessibleDescription="Windows startup settings are unavailable.";
        }finally{readingStartup=false;}
        startup.Invalidate();
    }
    void SetStartup(bool enabled){
        try{
            var service=WindowsStartup.User;
            var old=service.Get();
            string exe=WindowsStartup.Executable;
            if(!enabled){
                if(old?.Is(exe)==true)service.Set(old,null);
            }else if(old?.Is(exe)!=true){
                if(old!=null&&MessageBox.Show(this,"Start this copy when you sign in instead of the other Cat Cursor folder?",
                        "Start with Windows",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                int current=Query(0);
                if(current==0)throw new IOException("The running cursor did not respond. Try again.");
                service.Set(old,new(exe,(current&2)!=0));
            }
        }catch(Exception e)when(WindowsStartup.Recoverable(e)){
            MessageBox.Show(this,e.Message,"Couldn’t change startup",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }finally{RefreshStartup();}
    }
    void ImportCoat(){
        if(!CoatTransfer.Pick(this,out var coat))return;
        Send(4,(int)Coat.Custom);
        if(coat is {Marks.Length:>0,MapOnly:false}&&ForegroundWatch.GetWindowThreadProcessId(owner,out var pid)!=0)
            PaintPlan.Start(owner,pid);
        if(Skin==Coat.Custom)Go(0);
        else MessageBox.Show(this,"Your design is saved. Choose My cat in Coats to apply it.","Coat imported");
    }
    void RefreshState(){int value=Query(0);if(value!=0)UpdateState(value,Query(18));}
    void UpdateState(int bits,int centiHz,bool force=false){
        long current=File.GetLastWriteTimeUtc(Pattern.Location).Ticks;
        bool changed=saved!=current;
        if(!force&&!changed&&bits==state){
            if(rate!=centiHz){
                rate=centiHz;
                if(page==1)motion.Invalidate(new Rectangle(U(31),motion.AutoScrollPosition.Y+U(71),motion.ClientSize.Width-U(62),U(26)));
            }
            return;
        }
        var priorCoat=Skin;
        state=bits;rate=centiHz;saved=current;
        if(page==3&&(priorCoat!=Skin||changed&&Skin==Coat.Custom))sizes?.ShowSizes(Query(CursorSizes.Read),Skin);
        var selected=Skin;
        if(changed){
            var tile=choices[Coat.Custom];tile.Portrait?.Dispose();tile.Portrait=Coats.Head(Coat.Custom);Arrange();
        }
        foreach(var (coat,tile) in choices){
            tile.Selected=coat==selected;tile.AccessibleDescription=tile.Selected?"Current coat":"Choose this coat";tile.Invalidate();
        }
        pause.Text=Flag(0)?"Resume":"Pause";pause.AccessibleName=pause.Text;pause.Glyph=Flag(0)?"\ue768":"\ue769";pause.Invalidate();
        play.Enabled=!Flag(0)&&!Flag(2);
        string status=Flag(0)?"Paused":Flag(2)?"Hidden in this app":(Flag(1)?"Dot on":"Standard pointer")+"   ·   "+Cap+" Hz";
        scene.ShowCoat(selected,status,changed&&selected==Coat.Custom||force);
        foreach(var (op,b) in switches){
            b.Checked=Flag(op switch{6=>3,2=>1,9=>5,8=>4,11=>7,10=>6,15=>10,13=>8,21=>30,_=>9});
            b.Enabled=op switch{13=>Selection(12)!=1,2=>!Flag(0),_=>true};b.Invalidate();
        }
        foreach(var (op,b) in selectors){
            int k=Selection(op);
            b.Text=op switch{5=>Cap+" Hz",7=>timings[Math.Clamp(k,0,2)],_=>rest[Math.Clamp(k,0,2)]};
            b.AccessibleName=b.AccessibleDescription+" — "+b.Text;b.Enabled=op!=7||Flag(3);b.Invalidate();
        }
        motion.Invalidate();
    }
    void Palette(){
        if(!ready||IsDisposed)return;
        T.Frame(this);BackColor=gallery.BackColor=motion.BackColor=T.Paper;rail.BackColor=T.Panel;
        ForeColor=T.Ink;theme.Text=T.Mode=="System"?"Use system":T.Mode+" mode";theme.AccessibleName="Theme, "+T.Mode;
        theme.Glyph=T.Dark?"\ue708":"\ue706";picker?.Palette();sizes?.Palette();releases?.Palette();Invalidate(true);
    }
    void Go(int n){
        sizes?.Flush();
        page=Math.Clamp(n,0,nav.Length-1);
        if(page==1)RefreshStartup();
        if(page==3&&sizes==null){sizes=new SizePage((op,code)=>Query(op,code));Controls.Add(sizes);}
        if(page==4&&releases==null){releases=new ReleasePage(preview,()=>Query(ReleaseWatch.Reload),ImportCoat);Controls.Add(releases);}
        if(sizes!=null)sizes.Visible=page==3;
        if(releases!=null)releases.Visible=page==4;
        if(page==2&&picker==null){
            try{
                picker=new AppPicker(preview?new Rules():Rules.Load(),()=>{if(!preview)Native.PostMessageW(owner,ForegroundWatch.Reload,0,0);},preview){
                    TopLevel=false,FormBorderStyle=FormBorderStyle.None,MinimumSize=Size.Empty,StartPosition=FormStartPosition.Manual};
                Controls.Add(picker);picker.Palette();
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"Could not open app rules");page=0;}
        }
        for(int i=0;i<nav.Length;i++){nav[i].Selected=i==page;nav[i].AccessibleDescription=page==i?"Current page":"";nav[i].Invalidate();}
        gallery.Visible=page==0;motion.Visible=page==1;
        if(picker!=null){picker.Visible=page==2;if(page==2){picker.StartScan();picker.Find();}}
        Arrange();
        if(preview)UpdateState(state,rate,true);else RefreshState();
        if(page==3)sizes!.ShowSizes(Query(CursorSizes.Read),Skin);
    }
    protected override void WndProc(ref Message m){
        if(ready&&m.Msg==Jump){Go((int)m.WParam);return;}
        base.WndProc(ref m);
    }
    protected override bool ProcessCmdKey(ref Message m,Keys keys){
        if(ready){
            if(keys>=(Keys.Control|Keys.D1)&&keys<=(Keys.Control|Keys.D5)){Go((int)keys-(int)(Keys.Control|Keys.D1));return true;}
            if(keys==(Keys.Control|Keys.E)){Send(3);return true;}
            if(keys==(Keys.Control|Keys.F)){Go(2);picker?.Find();return true;}
            if(keys==Keys.F5&&page==2){picker?.Reload();return true;}
            if(keys==Keys.Escape){Close();return true;}
        }
        return base.ProcessCmdKey(ref m,keys);
    }
    protected override void Dispose(bool disposing){
        if(disposing&&ready){sizes?.Flush();ready=false;T.Changed-=Palette;poll.Dispose();tips.Dispose();appIcon?.Dispose();}
        base.Dispose(disposing);
    }
    void SizeForScreen(bool first){
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize=SizeFromClientSize(new(Math.Min(U(905),area.Width-U(32)),Math.Min(U(556),area.Height-U(60))));
        if(first)ClientSize=new(Math.Min(U(1010),area.Width-U(42)),Math.Min(U(710),area.Height-U(73)));
        Arrange();
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e){base.OnDpiChanged(e);if(ready)SizeForScreen(false);}
    protected override void OnClientSizeChanged(EventArgs e){base.OnClientSizeChanged(e);if(ready)Arrange();}
    readonly Dictionary<int,Point> headings=new();
    void Arrange(){
        if(!ready)return;
        int h=ClientSize.Height,s=U(206),w=ClientSize.Width-s;
        rail.SetBounds(0,0,s,h);gallery.SetBounds(s,0,w,h);motion.Bounds=gallery.Bounds;
        if(picker!=null)picker.Bounds=gallery.Bounds;
        if(sizes!=null)sizes.Bounds=gallery.Bounds;
        if(releases!=null)releases.Bounds=gallery.Bounds;
        for(int i=0;i<nav.Length;i++)nav[i].SetBounds(U(12),U(88+45*i),s-U(24),U(43));
        studio.SetBounds(U(12),U(335),s-U(24),U(44));
        theme.SetBounds(U(12),h-U(156),s-U(24),U(43));
        pause.SetBounds(U(14),h-U(104),s-U(28),U(46));
        ArrangeGallery();ArrangeMotion();
        rail.Invalidate();gallery.Invalidate();motion.Invalidate();
    }
    int gridTop;
    void ArrangeGallery(){
        int u(int n)=>U(n);int colWidth=gallery.ClientSize.Width;
        int l=u(28),width=colWidth-2*l;
        int cols=width>=u(650)?4:3;
        bool custom=File.Exists(Pattern.Location);int count=choices.Count-(custom?0:1);
        int rows=(count+cols-1)/cols;
        int cell=Math.Clamp((gallery.ClientSize.Height-u(266))/rows,u(59),u(89));
        int hdr=Math.Clamp(gallery.ClientSize.Height-rows*cell-u(115),u(146),u(205));
        gridTop=hdr+u(102);
        gallery.AutoScrollMinSize=new(0,gridTop+rows*cell+u(18));
        int y=gallery.AutoScrollPosition.Y;
        width=gallery.ClientSize.Width-2*l;
        scene.SetBounds(l,y+u(26),width,hdr);
        dotColor.SetBounds(l+width-u(293),y+hdr+u(43),u(145),u(42));
        play.SetBounds(l+width-u(142),y+hdr+u(43),u(142),u(42));
        int j=0;
        foreach(var (coat,tile) in choices){
            tile.Visible=coat!=Coat.Custom||custom;
            int c=j%cols;
            tile.SetBounds(l+c*(width+u(6))/cols-u(2),y+gridTop+j/cols*cell,(width+u(6))/cols-u(2),cell-u(5));j++;
        }
    }
    void ArrangeMotion(){
        motion.AutoScrollMinSize=new(0,U(644));
        int y=motion.AutoScrollPosition.Y;
        int w=motion.ClientSize.Width-U(62),l=U(31),gap=U(18),half=(w-gap)/2;
        void Row(int op,int col,int top){switches[op].SetBounds(l+col*(half+gap),y+U(top),half,U(65));}
        int k=0;
        foreach(int op in new[]{5,7,12}){selectors[op].SetBounds(l+k*(w+U(12))/3,y+U(137),(w+U(12))/3-U(10),U(44));k++;}
        Row(6,0,233);Row(2,0,298);Row(14,0,363);Row(13,0,428);
        startup.SetBounds(l,y+U(493),half,U(65));
        Row(9,1,233);Row(8,1,298);Row(11,1,363);Row(10,1,428);Row(15,1,493);Row(21,1,558);
    }
    void PaintRail(object? sender,PaintEventArgs e){
        int w=rail.Width,h=rail.Height;var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        using var pen=new Pen(T.Line);g.DrawLine(pen,w-1,0,w-1,h);
        using var b=Coats.Head(Coat.Black);g.DrawImage(b,U(19),U(26),U(40),U(40));
        using var title=Desk.Typeface(this,20,true);using var f=Desk.Typeface(this,12);
        Desk.Text(g,"Cat Cursor",title,new(U(67),U(21),w-U(72),U(46)),T.Ink);
        g.DrawLine(pen,U(22),U(321),w-U(22),U(321));
        Desk.Text(g,BuildInfo.Edition,f,new(0,h-U(48),w,U(34)),T.Muted,TextFormatFlags.HorizontalCenter);
    }
    void PaintGallery(object? sender,PaintEventArgs e){
        using var f=Desk.Typeface(this,24,true);
        Desk.Text(e.Graphics,"Choose a coat",f,new(U(29),gallery.AutoScrollPosition.Y+gridTop-U(60),gallery.Width-U(370),U(42)),T.Ink);
    }
    void PaintMotion(object? sender,PaintEventArgs e){
        var g=e.Graphics;int y=motion.AutoScrollPosition.Y,w=motion.ClientSize.Width-U(62),l=U(31),half=(w-U(18))/2;
        using var title=Desk.Typeface(this,30,true);using var f=Desk.Typeface(this,15);using var b=Desk.Typeface(this,15,true);
        Desk.Text(g,"Movement",title,new(l,y+U(26),w,U(48)),T.Ink);
        Desk.Text(g,rate>0?$"{rate/100f:0.00} Hz   ·   "+(Flag(11)?"Synced to display":Flag(3)?"Monitor rate limit":"Fixed rate"):"Waiting for movement",f,new(l,y+U(73),w,U(22)),T.Muted);
        int k=0;foreach(string s in new[]{"Frame limit","Input timing","At rest"}){Desk.Text(g,s,b,new(l+k*(w+U(12))/3,y+U(110),w/3,U(24)),T.Ink);k++;}
        Desk.Text(g,"Pointer & display",b,new(l,y+U(198),half,U(25)),T.Ink);
        Desk.Text(g,"Reactions",b,new(l+half+U(18),y+U(198),half,U(25)),T.Ink);
        using var note=Desk.Typeface(this,13);
        string noteText=Selection(12) switch{0=>"The cat sits, naps, then fades if enabled.\nScrolling keeps it awake a little longer.",1=>"The cat stays seated while you read.",_=>"The cat settles down after a tail swish."};
        TextRenderer.DrawText(g,noteText,note,new Rectangle(l,y+U(575),half,U(63)),T.Muted,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
    }
    internal static int Check(string folder){
        Directory.CreateDirectory(folder);
        foreach(bool dark in new[]{false,true}){
            T.Preview(dark);
            using var form=new CatCenter(0,0,true);_=form.Handle;
            form.ClientSize=new(form.U(1010),form.U(710));
            form.ShowInTaskbar=false;form.Opacity=0;form.Show();
            foreach(int n in new[]{0,1,2,3,4}){
                form.Go(n);form.PerformLayout();
                if(n==1){
                    form.startup.Checked=!form.startup.Checked;
                    if(!form.startup.AutoCheck||!form.startup.Checked||form.startup.Bounds.IntersectsWith(form.switches[13].Bounds))
                        throw new Exception("Startup control failed");
                    if(!dark)form.startup.Checked=!form.startup.Checked;
                }
                if(n==3)form.sizes!.CheckControls();
                if(n==4)form.releases!.PreviewResult(!dark);
                if(n==0){form.scene.CheckMotion();form.ShowDot(dark?0x00b7d9:OptionalDot.Default);}
                using var bmp=new Bitmap(form.ClientSize.Width,form.ClientSize.Height);
                using var g=Graphics.FromImage(bmp);g.Clear(T.Paper);
                foreach(Control c in new Control[]{form.rail,n==0?form.gallery:n==1?form.motion:n==3?form.sizes!:n==4?form.releases!:form.picker!}){
                    _=c.Handle;using var a=new Bitmap(c.Width,c.Height);if(c is AppPicker rules){
                        using var sg=Graphics.FromImage(a);sg.Clear(T.Paper);rules.SampleArt(sg);
                    }else{
                        c.DrawToBitmap(a,c.ClientRectangle);
                        using var sg=Graphics.FromImage(a);
                        foreach(Control child in c.Controls){
                            if(!child.Visible)continue;
                            _=child.Handle;
                            using var b=new Bitmap(child.Width,child.Height);
                            child.DrawToBitmap(b,child.ClientRectangle);sg.DrawImageUnscaled(b,child.Location);
                        }
                    }
                    g.DrawImageUnscaled(a,c.Location);
                }
                bmp.Save(Path.Combine(folder,(dark?"Dark":"Light")+n+".png"),ImageFormat.Png);
            }
            if(form.choices.Count!=Coats.All.Length+1||form.switches.Count!=10)throw new Exception("Missing setting");
        }
        return 0;
    }
}


