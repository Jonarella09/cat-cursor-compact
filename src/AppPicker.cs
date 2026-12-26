using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Globalization;

// This is a short-lived second instance. Closing the window releases the entire index,
// icon cache, Shell COM objects, UI and search working set.
internal sealed class AppPicker : Form
{
    static Color paper=>CatTheme.Paper;
    static Color ink=>CatTheme.Ink;
    static Color grey=>CatTheme.Muted;
    static Color line=>CatTheme.Line;
    static Color green=>CatTheme.Accent;
    static Color tint=>CatTheme.Soft;
    static Color coral=>CatTheme.Coral;
    internal void Palette(){
        BackColor=paper;ForeColor=ink;
        search.BackColor=list.BackColor=empty.BackColor=refresh.BackColor=CatTheme.Panel;
        search.ForeColor=list.ForeColor=empty.ForeColor=refresh.ForeColor=screen.ForeColor=ink;
        add.BackColor=green;add.ForeColor=CatTheme.AccentInk;
        add.FlatAppearance.MouseOverBackColor=CatTheme.Dark?Color.FromArgb(161,234,211):Color.FromArgb(14,94,78);
        refresh.FlatAppearance.MouseOverBackColor=tint;
        foreach(var tab in tabs)tab.FlatAppearance.MouseOverBackColor=tint;
        CatTheme.Frame(this);
        if(IsHandleCreated)CatTheme.SetWindowTheme(list.Handle,CatTheme.Dark?"DarkMode_Explorer":"Explorer",null);
        Filter(preserve:true);Invalidate(true);
    }
    internal void Find(){search.Focus();search.SelectAll();}
    internal void Reload(){refresh.PerformClick();}
    internal void StartScan(){if(!preview&&!loading&&catalog.Count==0)_=Scan();}
    readonly Rules rules;
    readonly Action notify;
    readonly TextBox search = new(){BorderStyle=BorderStyle.None, PlaceholderText="Search apps, processes, publishers or paths",AccessibleName="Search applications"};
    readonly ListBox list = new(){IntegralHeight=false,DrawMode=DrawMode.OwnerDrawFixed,BorderStyle=BorderStyle.None,AccessibleName="Application visibility. Press Space to toggle."};
    readonly Label empty = new(){TextAlign=ContentAlignment.MiddleCenter,BackColor=Color.White};
    readonly CheckBox screen = new(){Text="Hide in full screen",AutoSize=false,Cursor=Cursors.Hand,AccessibleDescription="Hide when a foreground window covers an entire monitor."};
    readonly Button add,refresh;
    readonly Button[] tabs;
    readonly ToolTip tip=new(){InitialDelay=410,ReshowDelay=160,AutoPopDelay=9400};
    readonly Dictionary<string,Bitmap?> icons=new(StringComparer.OrdinalIgnoreCase);
    readonly CancellationTokenSource cancellation = new();
    readonly Bitmap mascot;
    readonly Icon? logo;
    List<AppEntry> catalog = new();
    string[] categories={"All apps","Open windows","Installed","Background","Hidden"};
    Font heading=null!, body=null!, strong=null!, small=null!, eyebrow=null!;
    int category,hot=-1;
    bool loading,failed,ready;
    readonly bool preview;
    int U(double n)=> (int)Math.Round(n*DeviceDpi/96.0);
    sealed record Row(AppEntry App,bool Hidden){
        public override string ToString()=>App.Name+"  "+App.Exe+(Hidden?"  Hidden":"  Cat on");
    }
    static unsafe Bitmap CatArt()
    {
        using var bank=new Atlas(Preferences.Load().ActiveCoat);
        var art=new Bitmap(Renderer.Size,Renderer.Size,PixelFormat.Format32bppPArgb);
        var area=art.LockBits(new Rectangle(Point.Empty,art.Size),ImageLockMode.WriteOnly,art.PixelFormat);
        try{bank.Expand(49*64+26*13+10,new Span<uint>((void*)area.Scan0,Renderer.Size*Renderer.Size),out _,out _);}
        finally{art.UnlockBits(area);}
        return art;
    }
    internal AppPicker(Rules initial, Action notify,bool preview=false)
    {
        rules=initial;
        this.notify=notify;
        this.preview=preview;
        Text=BuildInfo.RulesTitle;
        logo=Icon.ExtractAssociatedIcon(Application.ExecutablePath);Icon=logo;
        BackColor=paper;ForeColor=ink;DoubleBuffered=true;
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterScreen;
        KeyPreview=true;
        mascot=CatArt();
        Button MakeButton(string label,Color bg,Color fg)
        {
            var b=new Button{Text=label,Cursor=Cursors.Hand,UseVisualStyleBackColor=false,
                FlatStyle=FlatStyle.Flat,BackColor=bg,ForeColor=fg,TabStop=true};
            b.FlatAppearance.BorderSize=0;
            b.FlatAppearance.MouseOverBackColor=bg==ink?Color.FromArgb(55,67,64):Color.FromArgb(234,235,231);
            Controls.Add(b);return b;
        }
        Controls.Add(search);
        add=MakeButton("+  Add .exe",ink,Color.White);
        add.Click+=(_,_)=>Browse();
        refresh=MakeButton("Refresh",Color.White,ink);
        refresh.Click+=async (_,_)=>await Scan();
        tip.SetToolTip(refresh,"Refresh running and installed applications   ·   F5");
        tip.SetToolTip(add,"Pick an executable to hide the cat for all files with that name.");
        tabs=categories.Select((s,i)=>{
            var b=MakeButton(s,paper,grey);
            b.Click+=(_,_)=>{category=i;Filter();};
            return b;
        }).ToArray();
        screen.Checked=rules.HideFullscreen;
        screen.CheckedChanged+=(_,_)=>{
            if(rules.HideFullscreen==screen.Checked)return;
            rules.HideFullscreen=screen.Checked;
            if(!Save()){rules.HideFullscreen=!screen.Checked;screen.Checked=rules.HideFullscreen;}
        };
        tip.SetToolTip(screen,"Pause when the active window fills a monitor, including borderless games.");
        Controls.AddRange([list,empty,screen]);
        list.DrawItem+=DrawRow;
        list.MouseClick+=(_,e)=>{
            int i=list.IndexFromPoint(e.Location);
            if(e.Button==MouseButtons.Left&&i>=0)Toggle(i);
        };
        list.MouseMove+=(_,e)=>{
            int i=list.IndexFromPoint(e.Location);
            if(i==hot)return;
            hot=i;
            list.Cursor=i>=0?Cursors.Hand:Cursors.Default;
            list.Invalidate();
            if(i>=0 && i<list.Items.Count){
                var a=((Row)list.Items[i]!).App;
                tip.SetToolTip(list,string.Join("\n",new[]{a.Name,a.Publisher,a.Path,a.Id.StartsWith("app:")?a.Id[4..]:""}.Where(s=>s.Length>0)));
            }else tip.SetToolTip(list,"");
        };
        list.MouseLeave+=(_,_)=>{hot=-1;list.Invalidate();};
        list.KeyDown+=(_,e)=>{
            if(e.KeyCode==Keys.Space||e.KeyCode==Keys.Enter){
                if(list.SelectedIndex>=0)Toggle(list.SelectedIndex);
                e.SuppressKeyPress=true;
            }
        };
        KeyDown+=(_,e)=>{
            if(e.KeyCode==Keys.Escape){
                if(search.TextLength>0)search.Clear();else if(TopLevel)Close();else return;
            }
            else if(e.Control&&e.KeyCode==Keys.F){search.Focus();search.SelectAll();}
            else if(e.KeyCode==Keys.F5)refresh.PerformClick();
            else if(e.KeyCode==Keys.Down&&search.Focused&&list.Items.Count>0){
                list.Focus();list.SelectedIndex=0;
            }
            else return;
            e.SuppressKeyPress=true;
        };
        search.TextChanged+=(_,_)=>Filter();
        ready=true;
        SetSizes(true);Palette();
        Filter();
        if(!preview)Shown+=async (_,_)=>{search.Focus();await Scan();};
    }
    void SetSizes(bool initial)
    {
        Font Make(int size,bool bold=false)=>new("Segoe UI",U(size),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        var old=new[]{heading,body,strong,small,eyebrow};
        heading=Make(30,true);body=Make(15);strong=Make(15,true);small=Make(13);eyebrow=Make(12,true);
        Font=body;search.Font=body;list.Font=body;screen.Font=body;empty.Font=body;
        refresh.Font=strong;add.Font=strong;foreach(var tab in tabs)tab.Font=strong;
        foreach(var f in old)f?.Dispose();
        list.ItemHeight=Math.Min(255,U(66));
        MinimumSize=SizeFromClientSize(new(U(696),U(480)));
        if(!TopLevel)MinimumSize=Size.Empty;
        if(initial){
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize=new Size(Math.Min(U(780),area.Width-U(40)),Math.Min(U(735),area.Height-U(70)));
        }
        Arrange();
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e){base.OnDpiChanged(e);if(ready)SetSizes(false);}
    protected override void OnClientSizeChanged(EventArgs e){base.OnClientSizeChanged(e);if(ready)Arrange();}
    void Arrange()
    {
        int w=ClientSize.Width,h=ClientSize.Height;
        add.SetBounds(w-U(142),U(129),U(112),U(42));
        refresh.SetBounds(w-U(244),U(129),U(92),U(42));
        search.SetBounds(U(69),U(150)-search.PreferredHeight/2,Math.Max(20,w-U(338)),search.PreferredHeight);
        int x=U(30);
        int[] sizes={92,142,102,128,139};
        for(int i=0;i<tabs.Length;i++){tabs[i].SetBounds(x,U(185),U(sizes[i]),U(36));x+=U(sizes[i]+2);}
        list.SetBounds(U(30),U(234),w-U(60),Math.Max(1,h-U(300)));
        empty.Bounds=list.Bounds;
        screen.SetBounds(U(32),h-U(51),U(217),U(34));
        Invalidate();
    }
    static void Write(Graphics g,string value,Font f,Color color,Rectangle bounds,bool right=false)
    {
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var brush=new SolidBrush(color);
        using var format=new StringFormat(StringFormat.GenericTypographic){
            LineAlignment=StringAlignment.Center,Alignment=right?StringAlignment.Far:StringAlignment.Near,
            Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap
        };
        g.DrawString(value,f,brush,bounds,format);
    }
    static void Capsule(Graphics g,Color c,Rectangle b)
    {
        using var p=new GraphicsPath();
        int d=b.Height;
        p.AddArc(b.X,b.Y,d,d,90,180);p.AddArc(b.Right-d,b.Y,d,d,270,180);p.CloseFigure();
        using var brush=new SolidBrush(c);
        g.FillPath(brush,p);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);if(!ready)return;
        var g=e.Graphics;int w=ClientSize.Width,h=ClientSize.Height;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var greyPen=new Pen(line);
        using var inkPen=new Pen(grey,U(2));
        using var red=new SolidBrush(coral);
        g.FillEllipse(red,U(32),U(24),U(9),U(9));
        Write(g,TopLevel?"CAT CURSOR":"VISIBILITY",eyebrow,ink,new(U(49),U(17),U(93),U(22)));
        if(TopLevel)Write(g,BuildInfo.Edition,eyebrow,green,new(U(145),U(17),w-U(340),U(22)));
        Write(g,"App rules",heading,ink,new(U(30),U(40),w-U(210),U(44)));
        Write(g,"Choose where your cat appears. Rules follow the active window.",body,grey,new(U(32),U(84),w-U(196),U(27)));
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.DrawImage(mascot,new Rectangle(w-U(181),U(1),U(139),U(139)));
        g.FillEllipse(red,w-U(45),U(96),U(10),U(10));
        using var surface=new SolidBrush(CatTheme.Panel);
        g.FillRectangle(surface,U(30),U(129),w-U(284),U(42));
        g.DrawRectangle(greyPen,U(30),U(129),w-U(284),U(42));
        g.DrawEllipse(inkPen,U(45),U(142),U(12),U(12));
        g.DrawLine(inkPen,U(55),U(152),U(61),U(158));
        g.DrawRectangle(greyPen,list.Left-1,list.Top-1,list.Width+1,list.Height+1);
        string status=loading?"Finding applications…":failed?"Scan incomplete. Try Refresh.":$"{list.Items.Count} shown    /    {rules.Hidden.Count} hidden    ·    Saved locally";
        Write(g,status,small,grey,new(U(245),h-U(53),w-U(275),U(37)),true);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint ExtractIconExW(string path,int index,out nint big,nint small,uint n);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern uint GetDriveTypeW(string path);
    Bitmap? AppIcon(AppEntry app)
    {
        var path=app.Path;
        if(preview||path.Length<4||path[1]!=':'||!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
        if(icons.TryGetValue(path,out var found))return found;
        icons[path]=null;
        try{
            if(GetDriveTypeW(path[..3])!=3 || (File.GetAttributes(path)&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)return null;
            if(ExtractIconExW(path,0,out var h,0,1)==1&&h!=0){
                try { using var icon=Icon.FromHandle(h); return icons[path]=icon.ToBitmap(); }
                finally{DestroyIcon(h);}
            }
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException){}
        return null;
    }
    void DrawRow(object? sender,DrawItemEventArgs e)
    {
        if(e.Index<0||e.Index>=list.Items.Count)return;
        var row=(Row)list.Items[e.Index]!;
        var a=row.App;
        var b=e.Bounds;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var bg=new SolidBrush(e.Index==hot||e.State.HasFlag(DrawItemState.Focus)?tint:CatTheme.Panel);
        g.FillRectangle(bg,b);
        using var div=new Pen(line);
        g.DrawLine(div,b.Left+U(13),b.Bottom-1,b.Right-U(13),b.Bottom-1);
        int mid=b.Top+b.Height/2,right=b.Right,left=b.Left;
        Rectangle tile=new(left+U(16),mid-U(17),U(34),U(34));
        if(AppIcon(a) is Bitmap appIcon){
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(appIcon,tile);
        }else{
            int mark=a.Name.Length==0?0:a.Name[0];
            Color pastel=(mark%4) switch{0=>Color.FromArgb(252,231,215),1=>tint,2=>Color.FromArgb(226,233,249),_=>Color.FromArgb(239,231,247)};
            Capsule(g,pastel,tile);
            TextRenderer.DrawText(g,a.Name.Length>0?StringInfo.GetNextTextElement(a.Name).ToUpperInvariant():"?",strong,tile,mark%4==1?ink:Color.FromArgb(36,34,47),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        }
        string exe=a.Exe.Length==0?a.Id[4..]:a.Exe;
        string sub=string.IsNullOrWhiteSpace(a.Publisher)?exe:exe+"    ·    "+a.Publisher;
        Write(g,a.Name,strong,ink,new(left+U(64),mid-U(23),b.Width-U(322),U(24)));
        Write(g,sub,small,grey,new(left+U(64),mid+U(1),b.Width-U(322),U(21)));
        string tag=rules.ExeAlias(a)!=null?"By .exe":a.Visible?"Open":a.Running?"Background":a.Installed?"Installed":"Saved rule";
        Write(g,tag,small,a.Visible?green:grey,new(right-U(248),mid-U(15),U(100),U(30)),true);
        bool on=!row.Hidden;
        Write(g,on?"Cat on":"Hidden",strong,on?green:grey,new(right-U(139),mid-U(15),U(70),U(30)),true);
        Capsule(g,on?green:Color.FromArgb(159,165,163),new(right-U(58),mid-U(12),U(42),U(24)));
        using var thumb=new SolidBrush(CatTheme.AccentInk);
        g.FillEllipse(thumb,right-U(on?37:55),mid-U(9),U(18),U(18));
        if(e.State.HasFlag(DrawItemState.Focus))e.DrawFocusRectangle();
    }
    void Filter(int keep=-1,bool preserve=false)
    {
        if(!ready||IsDisposed)return;
        for(int i=0;i<tabs.Length;i++){
            var b=tabs[i];bool selected=category==i;
            b.BackColor=selected?tint:paper;
            b.ForeColor=selected?green:grey;
            b.Text=categories[i]+(i==4?$"  {rules.Hidden.Count}":"");
            b.AccessibleDescription=selected?"Selected app group":"Filter app list";
        }
        var words=search.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        bool Matches(AppEntry a) {
            foreach(var word in words)
                if(!(a.Name.Contains(word,StringComparison.CurrentCultureIgnoreCase)||
                    a.Exe.Contains(word,StringComparison.OrdinalIgnoreCase)||a.Id.Contains(word,StringComparison.OrdinalIgnoreCase)||
                    a.Publisher.Contains(word,StringComparison.CurrentCultureIgnoreCase)||
                    a.Aliases.Contains(word,StringComparison.CurrentCultureIgnoreCase)||a.Path.Contains(word,StringComparison.OrdinalIgnoreCase)))
                    return false;
            return true;
        }
        var rows=new List<Row>();
        var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var a in catalog.Concat(rules.Hidden.Select(h=>h.AsEntry()))){
            if(!known.Add(a.Id))continue;
            bool direct=rules.Has(a.Id);
            if((category switch{1=>a.Visible,2=>a.Installed,3=>a.Running&&!a.Visible,4=>direct,_=>true})&&Matches(a))
                rows.Add(new(a,direct||rules.ExeAlias(a)!=null));
        }
        static int Rank(AppEntry a)=>a.Visible?0:a.Installed&&!a.Running?1:2;
        if(category==0)rows=rows.OrderBy(r=>Rank(r.App)).ToList();
        int prior=list.TopIndex;
        if(preserve){
            if(list.SelectedItem is Row selected)keep=rows.FindIndex(r=>r.App.Id==selected.App.Id);
            if(prior>0&&prior<list.Items.Count){
                string anchor=((Row)list.Items[prior]!).App.Id;
                prior=Math.Max(0,rows.FindIndex(r=>r.App.Id==anchor));
            }
        }
        hot=-1;
        list.BeginUpdate();
        try{
            list.Items.Clear();
            list.Items.AddRange(rows.ToArray());
            if(rows.Count>0&&(keep>=0||preserve)){
                if(keep>=0)list.SelectedIndex=Math.Min(keep,rows.Count-1);
                list.TopIndex=Math.Clamp(prior,0,rows.Count-1);
            }
        } finally {list.EndUpdate();}
        empty.Text=loading?"Finding applications…":category==4&&words.Length==0?"The cat is on in every app.\nTurn it off in another tab to add a rule.":
            "No matches in this group.\nTry All apps or add an executable.";
        empty.Visible=rows.Count==0;
        if(rows.Count==0)empty.BringToFront();else list.BringToFront();
        Invalidate();
    }
    async Task Scan()
    {
        if(loading||IsDisposed||preview)return;
        loading=true;failed=false;refresh.Enabled=false;
        Filter(preserve:true);
        var token=cancellation.Token;
        IProgress<List<AppEntry>> interim=new Progress<List<AppEntry>>(rows=>{
            if(!IsDisposed&&loading&&!token.IsCancellationRequested&&catalog.Count==0){catalog=rows;Filter();}
        });
        try {catalog=await Task.Run(()=>AppCatalog.Scan(token,interim.Report),token);}
        catch(OperationCanceledException){return;}
        catch(Exception){failed=true;}
        finally{
            if(!IsDisposed&&!token.IsCancellationRequested){loading=false;refresh.Enabled=true;Filter(preserve:true);}
        }
    }
    bool Save()
    {
        if(preview)return true;
        try {rules.Save();notify();return true;}
        catch(Exception ex){
            MessageBox.Show(this,"Could not save the app rules. Keep Cat Cursor in a writable folder.\n\n"+ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return false;
        }
    }
    void Toggle(int i)
    {
        if(i<0||i>=list.Items.Count)return;
        var row=(Row)list.Items[i]!;
        var alias=rules.ExeAlias(row.App);
        if(alias!=null&&category!=4&&!preview&&
            MessageBox.Show(this,$"This rule hides the cat for every app named {row.App.Exe}. Remove the shared rule?",Text,
                MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        var backup=rules.Hidden.ToList();
        if(alias!=null&&category!=4)rules.Hidden.Remove(alias);
        rules.Set(row.App,!row.Hidden);
        if(!Save())rules.Hidden=backup;
        Filter(i);
    }
    void Browse()
    {
        using var dialog=new OpenFileDialog {Title="Hide the cat in an application",Filter="Applications (*.exe)|*.exe",CheckFileExists=true,Multiselect=false,RestoreDirectory=true};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        try{
            var found=AppCatalog.ForPath(dialog.FileName);
            var app=catalog.FirstOrDefault(a=>a.Path.Equals(found.Path,StringComparison.OrdinalIgnoreCase))??found;
            if(!rules.Has(app.Id)&&rules.ExeAlias(app)==null){
                rules.Set(app,true);
                if(!Save()){rules.Set(app,false);return;}
            }
            if(!catalog.Any(a=>a.Id.Equals(app.Id,StringComparison.OrdinalIgnoreCase)))catalog.Add(app);
            category=4;search.Clear();Filter();
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&ready){
            ready=false;cancellation.Cancel();cancellation.Dispose();tip.Dispose();
            foreach(var b in icons.Values)b?.Dispose();
            mascot.Dispose();logo?.Dispose();
            foreach(var f in new[]{heading,body,strong,small,eyebrow})f?.Dispose();
        }
        base.Dispose(disposing);
    }

    internal void SampleArt(Graphics g){
        var r=rules;var form=this;
        static AppEntry Make(string name,string exe,string vendor, int kind=0)=>new("exe:"+exe.ToLowerInvariant(),name,exe,"",vendor,"",kind==0,kind!=1,kind==1);
        var rows=new List<AppEntry>{
            Make("Canvas Studio","canvas.exe","Northlight"),
            Make("Flight Deck","fd_win64.exe","Altitude Games"),
            Make("Orbit Browser","orbit.exe","Orbit"),
            Make("Paper Notes","paper.exe","Field Office"),
            Make("Studio Mixer","mix_host.exe","Radio Room"),
            Make("Trail Maps","tmap.exe","Field Office",1),
            Make("Weather Desk","weather.exe","Vista",1),
            Make("Update service","background_host.exe","Northlight",2)};
        r.Set(rows[1],true);
        catalog=rows;Filter();
            form.OnPaint(new PaintEventArgs(g,form.ClientRectangle));
            foreach(Control control in form.Controls){
                if(control==form.list||control==form.empty||control==form.search)continue;
                _=control.Handle;
                using var element=new Bitmap(control.Width,control.Height,PixelFormat.Format32bppRgb);
                control.DrawToBitmap(element,control.ClientRectangle);
                g.DrawImageUnscaled(element,control.Location);
            }
            Write(g,form.search.PlaceholderText,form.body,grey,form.search.Bounds);
            var area=form.list.Bounds;
            using var rowsImage=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            using var rg=Graphics.FromImage(rowsImage);
            rg.Clear(CatTheme.Panel);
            for(int i=0;i<form.list.Items.Count;i++)form.DrawRow(form.list,new DrawItemEventArgs(rg,form.Font,
                new Rectangle(0,i*form.list.ItemHeight,area.Width,form.list.ItemHeight),i,DrawItemState.None));
            g.DrawImageUnscaled(rowsImage,area.Location);
    }
    // Uses only fictional rows and in-memory rules. Never opens a visible top-level window.
    internal static void SelfTest(string? file)
    {
        var r=new Rules();
        static AppEntry Make(string name,string exe,string vendor, int kind=0)=>new("exe:"+exe.ToLowerInvariant(),name,exe,"",vendor,"",kind==0,kind!=1,kind==1);
        var rows=new List<AppEntry>{
            Make("Canvas Studio","canvas.exe","Northlight"),
            Make("Flight Deck","fd_win64.exe","Altitude Games"),
            Make("Orbit Browser","orbit.exe","Orbit"),
            Make("Paper Notes","paper.exe","Field Office"),
            Make("Studio Mixer","mix_host.exe","Radio Room"),
            Make("Trail Maps","tmap.exe","Field Office",1),
            Make("Weather Desk","weather.exe","Vista",1),
            Make("Update service","background_host.exe","Northlight",2)};
        r.Set(rows[1],true);
        using var form=new AppPicker(r,()=>throw new Exception("Preview must never persist."),true);
        _=form.Handle;
        if(form.Text!=BuildInfo.RulesTitle)throw new InvalidOperationException("App rules version missing");
        Console.WriteLine(form.Text);
        form.ClientSize=new(form.U(780),form.U(762));
        form.catalog=rows;
        form.Filter();
        if(form.list.Items.Count!=8)throw new Exception("App list mismatch");
        if(file!=null){
            // DrawToBitmap on an unshown form does not invoke owner-draw ListBox painting.
            using var image=new Bitmap(form.ClientSize.Width,form.ClientSize.Height,PixelFormat.Format32bppRgb);
            using var g=Graphics.FromImage(image);
            g.Clear(paper);
            form.OnPaint(new PaintEventArgs(g,form.ClientRectangle));
            foreach(Control control in form.Controls){
                if(control==form.list||control==form.empty||control==form.search)continue;
                _=control.Handle;
                using var element=new Bitmap(control.Width,control.Height,PixelFormat.Format32bppRgb);
                control.DrawToBitmap(element,control.ClientRectangle);
                g.DrawImageUnscaled(element,control.Location);
            }
            Write(g,form.search.PlaceholderText,form.body,grey,form.search.Bounds);
            var area=form.list.Bounds;
            using var rowsImage=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            using var rg=Graphics.FromImage(rowsImage);
            rg.Clear(CatTheme.Panel);
            for(int i=0;i<form.list.Items.Count;i++)form.DrawRow(form.list,new DrawItemEventArgs(rg,form.Font,
                new Rectangle(0,i*form.list.ItemHeight,area.Width,form.list.ItemHeight),i,DrawItemState.None));
            g.DrawImageUnscaled(rowsImage,area.Location);image.Save(file,ImageFormat.Png);
        }
        form.search.Text="altitude win64";
        if(form.list.Items.Count!=1)throw new Exception("Search failure");
        form.Toggle(0);
        if(r.Hidden.Count!=0)throw new Exception("Toggle failure");
        form.Toggle(0);
        form.search.Clear();
        int[] counts={8,5,2,1,1};
        for(int i=0;i<counts.Length;i++){
            form.category=i;form.Filter();
            if(form.list.Items.Count!=counts[i])throw new Exception("Filter failure");
        }
        form.screen.Checked=true;
        if(!r.Blocks("exe:FD_WIN64.EXE","",false)||r.Blocks("exe:paper.exe","",false)||!r.Blocks("","",true))
            throw new Exception("Rule failure");
        Console.WriteLine("Hidden UI sample passed. Search, toggle, five categories, case folding, full-screen option. No changes saved.");
    }
}
