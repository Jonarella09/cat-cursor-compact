using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using T=CatTheme;

// Loaded only by the short-lived settings process.
internal static partial class OwnerTools
{
    internal static void Show(IWin32Window owner,nint overlay,Func<int,int,int> query,Action<int> jump){
        int target;
        using(var dialog=new ToolsWindow(overlay,query,AppContext.BaseDirectory)){
            dialog.ShowDialog(owner);
            target=dialog.Target;
        }
        if(target>=0)jump(target);
    }

    static readonly (int Page,string Title,string Icon,string Terms)[] Pages=[
        (0,"Coats","\ue8d4","skin fur colors colour tricks coat studio custom pattern"),
        (10,"Pointer style","\ue962","dot cursor color colour fill pulse outline shapes ring target plus diamond square paw heart star spark cat clover size diameter click"),
        (1,"Movement","\ue916","motion fps rate refresh hz sync display monitor frame limit timing marker reactions roll wheel scroll gestures nap fade busy rest stride shake look ahead composition"),
        (5,"Windows","\ue713","startup start with windows login sign in desktop shortcut start menu all apps keyboard hotkeys"),
        (2,"App rules","\ue71d","apps applications hide exclude exceptions profiles fullscreen full screen games browser playback video youtube movies streaming player"),
        (3,"Cat size","\ue740","scale zoom smaller bigger normal menu sizing resize"),
        (4,"Updates","\ue895","downloads release version automatic install upgrade"),
        (9,"Rotate cats","\ue72c","rotation schedule daily randomly random timer interval automatic switch favorites"),
        (6,"My cats","\ue8f1","saved library favorites share import export history versions designs"),
        (7,"Behavior & typing","\ue765","behaviour personality idle explore companion roam roaming taskbar corner edge full screen energy curiosity affection reduce motion typing paws test hide shrink precision battery power keyboard hotkeys global ctrl alt f8 f9 pause")
    ];
    static readonly (string Name,int Max)[] Saved=[
        ("Appearance.json",4096),("App rules.json",4<<20),("Theme.txt",64),
        (RotationPlan.FileName,RotationPlan.Limit),("Important alerts.on",32),("Automatic updates.off",4096),("My cat.json",1<<20),("My Cats/Library.json",32<<20)
    ];
    static bool Recoverable(Exception e)=>e is IOException or UnauthorizedAccessException or InvalidDataException
        or NotSupportedException or System.Security.SecurityException;
    static bool Present(string path){
        try{
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Choose a local folder without links.");
            return true;
        }catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    static IEnumerable<(string Name,string Path,int Max)> Files(string root){
        foreach(var (name,max) in Saved){
            if(name.Contains('/')&&!Present(Path.Combine(root,"My Cats")))continue;
            string path=Path.Combine(root,name);
            if(Present(path))yield return (name,path,max);
        }
    }
    static string SizeText(long bytes)=>bytes switch{
        >=1048576=>$"{bytes/1048576d:N1} MiB",>=1024=>$"{bytes/1024d:N1} KiB",_=>$"{bytes} B"
    };
    static string[] Storage(string root){
        long art=0,app=0,saved=0;
        foreach(var file in new DirectoryInfo(root).EnumerateFiles()){
            if((file.Attributes&FileAttributes.ReparsePoint)!=0)continue;
            switch(file.Extension.ToLowerInvariant()){
                case ".frames" or ".bin" or ".rig" or ".paint" or ".cur":art+=file.Length;break;
                case ".dll" or ".exe" or ".dat":app+=file.Length;break;
            }
        }
        var draw=Path.Combine(root,"Draw");
        if(Directory.Exists(draw))foreach(var f in new DirectoryInfo(draw).EnumerateFiles("*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true}))app+=f.Length;
        foreach(var file in Files(root))saved+=new FileInfo(file.Path).Length;
        return [SizeText(art),SizeText(app),SizeText(saved)];
    }

    // A fixed list keeps drafts, logs, update addresses and arbitrary files out.
    static byte[] Backup(string root){
        using var bytes=new MemoryStream();
        using(var archive=new ZipArchive(bytes,ZipArchiveMode.Create,true)){
            int count=0;
            foreach(var file in Files(root)){
                using var input=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                if(input.Length>file.Max)throw new InvalidDataException("Check the size of "+file.Name+".");
                using var output=archive.CreateEntry(file.Name,CompressionLevel.Fastest).Open();
                input.CopyTo(output);
                count++;
            }
            if(count==0)throw new InvalidDataException("Save a design or change a setting before you make a backup.");
        }
        // Check the exact snapshot we will export, even if a setting changed during capture.
        bytes.Position=0;
        try{
            using var validated=ValidatedBackup.Open(root,bytes);
        }catch(Exception e)when(e is System.Text.Json.JsonException or ArgumentException){
            throw new InvalidDataException("Check the saved settings, app rules and cat designs. The backup could not be restored.",e);
        }
        return bytes.ToArray();
    }

    // Publish only complete files. A failed write or a name collision leaves existing backups alone.
    static void WriteExport(string path,byte[] bytes){
        var temp=Path.Combine(Path.GetDirectoryName(path)!,".cat-export-"+Guid.NewGuid().ToString("N")+".tmp");
        var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try{
            using(file){file.Write(bytes);file.Flush(true);}
            File.Move(temp,path,false);
        }catch{
            File.Delete(temp);
            throw;
        }
    }

    // Read counters only for the process that owns the overlay window.
    [StructLayout(LayoutKind.Sequential)]
    struct Counters{
        public uint Size,PageFaults;
        public nuint PeakWorkingSet,WorkingSet,PeakPaged,Paged,PeakNonPaged,NonPaged,Pagefile,PeakPagefile;
    }
    [DllImport("kernel32.dll")]
    static extern bool K32GetProcessMemoryInfo(nint process,out Counters data,uint size);
    sealed class ToolsWindow:Form
    {
        readonly System.Windows.Forms.Timer timer=new(){Interval=1000};
        readonly CanvasPanel body=new(){Dock=DockStyle.Fill,AutoScroll=true};
        readonly TextBox search=new(){PlaceholderText="Search settings",AccessibleName="Search settings",BorderStyle=BorderStyle.FixedSingle,MaxLength=96};
        readonly Font title=new("Segoe UI",14,FontStyle.Bold),value=new("Segoe UI",13,FontStyle.Bold),regular=new("Segoe UI",10);
        readonly Label cpu,ram,rate,status,empty;
        readonly Label[] sizes=new Label[3];
        readonly List<DeskButton> links=[];
        readonly Func<int,int,int> query;
        readonly nint overlay;
        readonly string root;
        Process? process;
        long stamp;
        TimeSpan consumed;
        internal int Target=-1;
        internal ToolsWindow(nint overlay,Func<int,int,int> query,string root){
            this.overlay=overlay;this.query=query;this.root=root;
            Text="Tools   /   "+BuildInfo.Product;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterParent;MinimizeBox=MaximizeBox=ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            Font=regular;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize=new Size(Math.Min(774,Math.Max(320,area.Width*96/DeviceDpi-60)),Math.Min(510,Math.Max(320,area.Height*96/DeviceDpi-94)));
            Controls.Add(body);
            void Place(Control c,int x,int y,int w,int h){
                c.SetBounds(x,y,w,h);body.Controls.Add(c);
            }
            Label Say(string text,int x,int y,int w,Font? font=null){
                var l=new Label{Text=text,Font=font??regular,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
                Place(l,x,y,w,font==null?24:32);return l;
            }
            Say("Find a setting",24,16,220,title);
            Place(search,24,62,220,30);
            empty=Say("Try another keyword.",24,110,220);
            foreach(var item in Pages){
                var button=new DeskButton(item.Title,()=>{Target=item.Page;Close();},item.Icon){Quiet=true,EndGlyph="\ue76c"};
                Place(button,18,99+links.Count*34,232,33);
                links.Add(button);
            }
            search.TextChanged+=(_,_)=>Filter();
            search.KeyDown+=(_,e)=>{
                if(e.KeyCode is not (Keys.Enter or Keys.Down))return;
                e.SuppressKeyPress=true;
                var first=links.FirstOrDefault(b=>b.Visible);
                if(e.KeyCode==Keys.Enter)first?.PerformClick();else first?.Focus();
            };
            Place(new DeskButton("Done",Close){Primary=true},22,440,224,44);
            Say("Cursor performance",278,16,440,title);
            string[] metrics=["CPU","RAM • working set","Target cadence"];
            for(int i=0;i<3;i++)Say(metrics[i],278+156*i,56,150);
            cpu=Say("Sampling…",278,79,150,value);
            ram=Say("—",434,79,150,value);
            rate=Say("—",590,79,160,value);
            status=Say("",278,114,460);
            Say("Tools samples the cursor once a second until you close this window.",278,137,470);
            Say("Storage",278,176,238,title);
            Place(new DeskButton("Refresh",ReadStorage,"\ue72c"){Quiet=true},600,173,140,38);
            string[] groups=["Animation files and paint cache","Program and runtime files","Saved settings, rules and cats"];
            for(int i=0;i<3;i++){
                Say(groups[i],278,217+i*26,308);
                sizes[i]=Say("—",590,217+i*26,140);
                sizes[i].TextAlign=ContentAlignment.MiddleRight;
            }
            Say("Save a local copy",278,308,440,title);
            Place(new DeskButton("Save diagnostics",()=>Export(false),"\ue9d9"),274,350,187,44);
            Place(new DeskButton("Back up settings",()=>Export(true)),463,350,166,44);
            Place(new DeskButton("Restore…",()=>PickBackup(this,root)),631,350,104,44);
            Say("Diagnostics include version, performance and storage totals.",278,405,464);
            Say("Backups include saved cats, settings and app names from rules.",278,430,464);
            Say("Keep your ZIP private. Tools uploads nothing.",278,455,464);
            body.Paint+=(_,e)=>{
                using var edge=new Pen(T.Line);
                int X(int x)=>body.U(x)+body.AutoScrollPosition.X;
                int Y(int y)=>body.U(y)+body.AutoScrollPosition.Y;
                e.Graphics.DrawLine(edge,X(260),Y(20),X(260),Y(482));
                e.Graphics.DrawLine(edge,X(278),Y(168),X(734),Y(168));
                e.Graphics.DrawLine(edge,X(278),Y(300),X(734),Y(300));
            };
            timer.Tick+=(_,_)=>Sample();
            Load+=(_,_)=>{Filter();ReadStorage();Sample();timer.Start();ActiveControl=search;};
            T.Changed+=Palette;Palette();
        }
        void Palette(){
            T.Frame(this);BackColor=body.BackColor=T.Paper;ForeColor=search.ForeColor=T.Ink;search.BackColor=T.Panel;
            foreach(Control c in body.Controls)if(c is Label)c.ForeColor=c.Font==regular?T.Muted:c.Font==value&&!T.Contrast?T.Accent:T.Ink;
            body.Invalidate(true);
        }
        void Filter(){
            var words=search.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            int shown=0;
            for(int i=0;i<links.Count;i++){
                var link=links[i];
                string terms=Pages[i].Title+" "+Pages[i].Terms;
                bool match=words.All(word=>terms.Contains(word,StringComparison.OrdinalIgnoreCase));
                link.Visible=match;
                if(match)link.Top=body.AutoScrollPosition.Y+body.U(99+34*shown++);
            }
            empty.Visible=shown==0;
        }
        void ReadStorage(){
            try{
                var result=Storage(root);
                for(int i=0;i<3;i++)sizes[i].Text=result[i];
            }catch(Exception e)when(Recoverable(e)){
                foreach(var size in sizes)size.Text="Unavailable";
            }
        }
        void Sample(){
            int flags=query(0,0),hz=flags==0?0:query(18,0);
            rate.Text=hz>0?$"{hz/100d:0.00} Hz":"—";
            string sync=(flags&2048)!=0?"Display sync":(flags&8)!=0?"Monitor limit":"Fixed rate";
            string state=(flags&1)!=0?"Paused":(flags&4)!=0?"Hidden by rule":"Running";
            status.Text=flags==0?"Waiting for the cursor":$"{state}   ·   {sync}   ·   Frame limit {(flags>>21)&255} Hz";
            try{
                if(overlay==0||ForegroundWatch.GetWindowThreadProcessId(overlay,out uint pid)==0||pid==0)
                    throw new InvalidOperationException();
                process??=Process.GetProcessById((int)pid);
                if(process.Id!=pid||process.HasExited)throw new InvalidOperationException();
                var now=Stopwatch.GetTimestamp();
                var time=process.TotalProcessorTime;
                if(stamp!=0){
                    double percent=100*(time-consumed).TotalSeconds/Stopwatch.GetElapsedTime(stamp,now).TotalSeconds/Environment.ProcessorCount;
                    cpu.Text=$"{Math.Clamp(percent,0,100):0.00}%";
                }
                consumed=time;stamp=now;
                ram.Text=K32GetProcessMemoryInfo(process.Handle,out var info,(uint)Marshal.SizeOf<Counters>())?SizeText((long)info.WorkingSet):"—";
            }catch(Exception e)when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException){
                cpu.Text=ram.Text="—";stamp=0;
                process?.Dispose();process=null;
            }
        }
        string Report()=>string.Join(Environment.NewLine,BuildInfo.Product,
            $"Overlay CPU   {cpu.Text}",$"Working set   {ram.Text}",$"Target cadence   {rate.Text}",status.Text,
            $"Animation and cache   {sizes[0].Text}",$"Program and runtime   {sizes[1].Text}",$"Settings and cats   {sizes[2].Text}");
        void Export(bool backup){
            string ext=backup?"zip":"txt";
            using var dialog=new SaveFileDialog{
                Title=backup?"Back up settings":"Save diagnostics",RestoreDirectory=true,DefaultExt=ext,
                Filter=backup?"ZIP archive (*.zip)|*.zip":"Text file (*.txt)|*.txt",
                FileName=$"Cat Cursor {(backup?"backup":"diagnostics")} {DateTime.Now:yyyy-MM-dd HHmmss}.{ext}"
            };
            // An export always gets a new name. Keep the dialog open on a collision.
            dialog.OverwritePrompt=false;
            dialog.FileOk+=(_,e)=>{
                if(!File.Exists(dialog.FileName))return;
                e.Cancel=true;
                MessageBox.Show(this,"Choose a different name to keep the existing file.","File already exists",
                    MessageBoxButtons.OK,MessageBoxIcon.Information);
            };
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            try{
                if(!Path.GetExtension(dialog.FileName).Equals("."+ext,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Choose a file name ending in ."+ext+".");
                ReadStorage();
                WriteExport(dialog.FileName,backup?Backup(root):Encoding.UTF8.GetBytes(Report()));
            }catch(Exception e)when(Recoverable(e)){
                MessageBox.Show(this,e is InvalidDataException?e.Message:"Choose a new file name in a writable folder and check free space.",
                    "Couldn’t save the file",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key){
            if(key==Keys.Escape){Close();return true;}
            if(key==(Keys.Control|Keys.F)){search.Focus();search.SelectAll();return true;}
            return base.ProcessCmdKey(ref m,key);
        }
        protected override void Dispose(bool disposing){
            bool release=disposing&&!IsDisposed;
            if(release){T.Changed-=Palette;timer.Dispose();process?.Dispose();}
            base.Dispose(disposing);
            if(release){regular.Dispose();title.Dispose();value.Dispose();}
        }

        internal void Verify(string path,bool dark){
            Show();
            // Read the test process through its own probe window.
            if(ForegroundWatch.GetWindowThreadProcessId(overlay,out uint pid)==0||pid!=Environment.ProcessId)
                throw new Exception("Tools test process");
            Sample();
            if(!timer.Enabled||!cpu.Text.EndsWith('%')||ram.Text=="—"||!rate.Text.EndsWith(" Hz")||Report().Contains("private-app")||Report().Contains(root))
                throw new Exception("Tools diagnostics");
            using var bitmap=new Bitmap(body.Width,body.Height);
            body.DrawToBitmap(bitmap,body.ClientRectangle);
            bitmap.Save(Path.Combine(path,dark?"Tools-dark.png":"Tools-light.png"),System.Drawing.Imaging.ImageFormat.Png);
            foreach(var (words,expected) in new[]{("paw",10),("shape",10),("typing",7),("startup",5),("desktop",5),("rotation",9),("refresh",1)}){
                search.Text=words;
                int i=links.FindIndex(b=>b.Visible);
                if(i<0||Pages[i].Page!=expected)throw new Exception("Search route "+words);
            }
            search.Text="zzzzzz";
            if(!empty.Visible)throw new Exception("Empty tools search");
            search.Text="battery";
            var match=links.Single(x=>x.Visible);
            match.PerformClick();
            if(Target!=7)throw new Exception("Tools navigation");
        }
    }
    static void TestBackup(string dir){
        CatLibrary.SeedRestoreTest(dir);
        string rulesPath=Path.Combine(dir,"App rules.json"),appearance=Path.Combine(dir,"Appearance.json");
        var rules=new Rules();
        rules.Hidden.Add(new("exe:private-app.exe","private-app","private-app.exe"));
        rules.Save(rulesPath);
        File.WriteAllText(Path.Combine(dir,"Update source.txt"),"private-address");
        string saved=Path.Combine(dir,"Saved.zip"),rejected=Path.Combine(dir,"Rejected.zip");
        WriteExport(saved,Backup(dir));
        var original=File.ReadAllBytes(saved);
        using(var zip=new ZipArchive(new MemoryStream(original),ZipArchiveMode.Read)){
            if(zip.Entries.Count!=2||zip.GetEntry("App rules.json")==null||zip.GetEntry("My Cats/Library.json")==null)
                throw new Exception("Tools backup scope");
        }
        void Reject(string path){
            try{WriteExport(path,Backup(dir));throw new Exception("Unrestorable settings exported");}
            catch(InvalidDataException){}
        }
        File.WriteAllText(rulesPath,"{");
        Reject(rejected);
        rules.Save(rulesPath);
        File.WriteAllText(appearance,"""{"Skin":"Custom"}""");
        Reject(saved);
        File.WriteAllText(appearance,"{}");
        try{WriteExport(saved,Backup(dir));throw new Exception("Existing backup overwritten");}
        catch(IOException){}
        if(File.Exists(rejected)||!File.ReadAllBytes(saved).SequenceEqual(original)||
           Directory.GetDirectories(dir,".restore-*").Length!=0||Directory.GetFiles(dir,".cat-export-*.tmp").Length!=0)
            throw new Exception("Failed backup changed files or left temporary data");
        CatLibrary.AssertRestored(dir);
        Console.WriteLine("Rejected corrupt rules and a missing custom coat. Preserved the earlier backup.");
    }
    internal static int Check(string scratch){
        TestRestore(scratch);
        string dir=Path.Combine(scratch,"Tools-"+Guid.NewGuid().ToString("N"));
        TestBackup(dir);
        using var probe=new Form{Opacity=0};
        try{
            foreach(bool dark in new[]{false,true}){
                T.Preview(dark);
                using var tool=new ToolsWindow(probe.Handle,(op,_)=>op switch{
                    18=>14397,0=>1<<29|144<<21|2048,_=>throw new Exception("Unexpected settings request")
                },dir){Opacity=0};
                tool.Verify(scratch,dark);
            }
        }finally{T.Refresh();}
        return 0;
    }
}
