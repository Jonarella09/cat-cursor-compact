using System.Diagnostics;
using System.Text.Json;
using System.IO.Compression;

internal static partial class DirectUpdate
{
    internal static bool Allowed(Version v,string name)=>name==Bundle||name==StableRelease.Package(v);
    internal static bool Supports(StableRelease? candidate)=>candidate is {Zip:not null}&&
        candidate.Source==StableRelease.Official&&Allowed(candidate.Version,candidate.Zip)&&candidate.Tag=="v"+candidate.Version;
    // Both 5.0.1 and 6.0 relaunch the overlay with no arguments or just --dot.
    // Inspect the worker's mutex without acquiring it or delaying startup.
    const string UpdateMutex=@"Local\CatCursorUpdate_68F90817";
    internal static bool InProgress(string name=UpdateMutex){
        try{
            if(!Mutex.TryOpenExisting(name,out var worker))return false;
            worker.Dispose();
            return true;
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
    }
    static string? SetupDirectory(string folder,Guid id){
        string temp=Path.Combine(Path.GetFullPath(folder),"CatSetup-"+id.ToString("N"));
        return Path.Combine(temp,Kit).Length<144?temp:null;
    }
    static int launching;
    internal static async void Launch(StableRelease release){
        if(!Supports(release)||release.Version<=StableRelease.Current)return;
        if(Interlocked.Exchange(ref launching,1)!=0)return;
        try{
            var baseDir=Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            using var active=Process.GetProcessById(Active());
            if(!AppPath(active).Equals(baseDir,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Open Updates in the running copy of Cat Cursor.");
            var work=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),Product,"Setup");
            string preferred=Path.Combine(baseDir,"Update workspace.txt");
            if(File.Exists(preferred)&&new FileInfo(preferred).Length<512){
                var saved=File.ReadAllText(preferred).Trim();
                if(saved.Length>=3&&char.IsAsciiLetter(saved[0])&&saved[1]==':'&&Path.IsPathFullyQualified(saved)&&
                   new DriveInfo(saved[..3]).DriveType==DriveType.Fixed&&Directory.Exists(saved)&&Room(saved))
                    work=Path.GetFullPath(saved);
            }
            if(!Room(work)||SetupDirectory(work,Guid.Empty)==null){
                using var picker=new FolderBrowserDialog{
                    Description="Choose a short folder with 4 GB free for temporary setup files. Cat Cursor will stay in its original location.",
                    UseDescriptionForTitle=true,ShowNewFolderButton=true};
                if(picker.ShowDialog()!=DialogResult.OK)return;
                work=picker.SelectedPath;
                if(!Room(work)||SetupDirectory(work,Guid.Empty)==null)throw new IOException("Please choose a short path with at least 4 GB free.");
            }
            if(Path.GetFullPath(work).StartsWith(Directory.GetParent(baseDir)!.FullName,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a setup folder outside this copy of Cat Cursor.");
            // The updater has its own runtime so it never locks files in the folder being renamed.
            string engine=Path.Combine(work,"CatCursorUpdater-"+Guid.NewGuid().ToString("N"));
            await Task.Run(()=>{
            Directory.CreateDirectory(engine);
            try{
                foreach(var path in Directory.EnumerateFiles(baseDir)){
                    string name=Path.GetFileName(path);
                    if(!name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)&&name is not (ExeName or "CatCursorCompact.deps.json" or "CatCursorCompact.runtimeconfig.json"))continue;
                    File.Copy(path,Path.Combine(engine,name));
                }
                using var child=Process.Start(Tool(Path.Combine(engine,ExeName),engine,"--install-release",active.Id.ToString(),release.Version.ToString(3),release.Zip!,work))
                    ??throw new IOException("Could not open the updater.");
            }catch{CleanEngine(engine);throw;}
            });
        }catch(Exception e){MessageBox.Show(e.Message,"Cat Cursor update",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        finally{Interlocked.Exchange(ref launching,0);}
    }
    static bool Shadow(string folder){
        string name=Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        const string prefix="CatCursorUpdater-";
        return name.StartsWith(prefix,StringComparison.Ordinal)&&Guid.TryParseExact(name[prefix.Length..],"N",out _);
    }
    static void CleanEngine(string folder,string? reference=null){
        if(!Shadow(folder)||!Directory.Exists(folder)||File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))return;
        try{
            var paths=Directory.GetFiles(folder);
            foreach(var file in paths){
                var name=Path.GetFileName(file);
                if(!name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)&&name is not (ExeName or "CatCursorCompact.deps.json" or "CatCursorCompact.runtimeconfig.json"))return;
                var source=Path.Combine(reference??AppContext.BaseDirectory,name);
                if(!File.Exists(source)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0||Hash(file)!=Hash(source))return;
            }
            foreach(var file in paths)File.Delete(file);
            Directory.Delete(folder,false);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    // Once the runtime is unloaded the previous installation reclaims only
    // identical worker binaries. No directory argument or arbitrary delete list.
    internal static int Retire(int id){
        try{
            using var worker=Process.GetProcessById(id);
            string file=worker.MainModule!.FileName;
            string folder=Path.GetDirectoryName(file)!;
            if(!Shadow(folder)||Hash(file)!=Hash(Environment.ProcessPath!)||
               Hash(Path.Combine(folder,"CatCursorCompact.dll"))!=Hash(Path.Combine(AppContext.BaseDirectory,"CatCursorCompact.dll")))return 2;
            using var ready=EventWaitHandle.OpenExisting(@"Local\CatCursorRetire_"+id);
            ready.Set();
            if(worker.WaitForExit(30000))CleanEngine(folder);
            return 0;
        }catch{return 1;}
    }
    static void RetireLater(string root){
        if(!Shadow(AppContext.BaseDirectory))return;
        try{
            string dir=Path.Combine(root,"App");
            if(Hash(Path.Combine(dir,"CatCursorCompact.dll"))!=Hash(Path.Combine(AppContext.BaseDirectory,"CatCursorCompact.dll")))return;
            using var ready=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CatCursorRetire_"+Environment.ProcessId);
            using var cleaner=Process.Start(Tool(Path.Combine(dir,ExeName),dir,"--retire-updater",Environment.ProcessId.ToString()));
            ready.WaitOne(3000);
        }catch{} // Cleanup must not invalidate a completed update.
    }
    static bool Room(string path){
        try{return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace>=4_000_000_000L;}
        catch(IOException){return false;}
    }
    [STAThread]
    internal static int Run(int owner,Version version,string package,string work){
        using var single=new Mutex(true,UpdateMutex,out bool first);
        if(!first){MessageBox.Show("An update is already in progress.","Cat Cursor");return 2;}
        Application.EnableVisualStyles();
        using var form=new ProgressWindow(owner,version,package,work);
        Application.Run(form);
        return form.Result;
    }
    sealed class ProgressWindow:Form{
        readonly CancellationTokenSource cancel=new();
        readonly Label title=new(),details=new(),percent=new(),hint=new();
        readonly ProgressBar bar=new(){Style=ProgressBarStyle.Continuous};
        readonly Button action=new(){Text="Cancel",FlatStyle=FlatStyle.Flat};
        readonly int pid;
        readonly Version version;
        readonly string package;
        readonly string work;
        bool committed,finished;
        internal int Result=1;
        internal ProgressWindow(int pid,Version version,string package,string work){
            this.pid=pid;this.version=version;this.package=package;this.work=work;
            Text="Cat Cursor update";StartPosition=FormStartPosition.CenterScreen;Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize=new Size(540,256);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
            Font=new Font("Segoe UI",10f);AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
            bool dark=!SystemInformation.HighContrast&&Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) is 0;
            BackColor=SystemInformation.HighContrast?SystemColors.Window:dark?Color.FromArgb(32,32,42):Color.FromArgb(255,253,247);
            ForeColor=SystemInformation.HighContrast?SystemColors.WindowText:dark?Color.WhiteSmoke:Color.FromArgb(37,34,46);
            title.Font=new Font("Segoe UI Semibold",18f);title.Text="Updating to "+version;
            details.Text="Looking for the official Windows download…";
            hint.Text="Keep using your cursor. It will restart when the update is ready. Old program files are removed after startup and settings checks pass.";
            percent.TextAlign=ContentAlignment.MiddleRight;
            title.SetBounds(26,20,480,44);details.SetBounds(28,78,422,33);percent.SetBounds(450,78,60,26);
            bar.SetBounds(30,116,480,10);hint.SetBounds(28,148,470,50);action.SetBounds(398,202,112,36);
            action.BackColor=SystemInformation.HighContrast?SystemColors.Control:Color.FromArgb(126,219,193);
            action.ForeColor=SystemInformation.HighContrast?SystemColors.ControlText:Color.FromArgb(14,45,44);
            action.FlatAppearance.BorderSize=0;action.Click+=(_,_)=>Close();
            Controls.AddRange([title,details,percent,bar,hint,action]);
            Shown+=StartUpdate;
            FormClosing+=(_,e)=>{
                if(finished||e.CloseReason==CloseReason.WindowsShutDown)return;
                e.Cancel=true;
                if(!committed){cancel.Cancel();action.Enabled=false;hint.Text="Stopping setup. Your current copy will stay in place.";}
            };
        }
        async void StartUpdate(object? sender,EventArgs args){
            var status=new Progress<(int value,string label)>(item=>{
                if(finished||IsDisposed)return;
                committed|=item.value>=94;
                action.Enabled=!committed&&!cancel.IsCancellationRequested;
                details.Text=item.label;bar.Value=item.value;percent.Text=item.value+"%";
            });
            try{
                await Task.Run(()=>Execute(pid,version,package,work,(value,label)=>{
                    Console.WriteLine($"{value} {label}");((IProgress<(int,string)>)status).Report((value,label));
                },cancel.Token));
                Result=0;finished=true;Close();return;
            }catch(OperationCanceledException)when(cancel.IsCancellationRequested){
                Result=2;finished=true;Close();return;
            }catch(Exception e){
                finished=true;Console.Error.WriteLine(e.GetType().Name+" "+e.Message);
                title.Text="Update stopped";details.Text="Cat Cursor "+version;hint.Text=e.Message;
                action.Enabled=true;action.Text="Close";
            }
        }
        protected override void Dispose(bool disposing){if(disposing)cancel.Dispose();base.Dispose(disposing);}
    }

    internal static int Test(){
        string testMutex=UpdateMutex+"_"+Guid.NewGuid().ToString("N");
        using(var worker=new Mutex(false,testMutex))
            Require(InProgress(testMutex),"Updater restart was not detected.");
        Require(!InProgress(testMutex),"Updater probe retained a handle.");
        string longest=@"C:\"+new string('x',75);
        Require(SetupDirectory(longest,Guid.Empty)!=null&&SetupDirectory(longest+"x",Guid.Empty)==null,
                "Expected the setup kit path to fit in 143 characters.");
        int count=0;
        void Reject(Action action){
            try{action();}catch(InvalidDataException){count++;return;}
            throw new Exception("Unexpected acceptance");
        }
        const string template="""
        {"draft":false,"prerelease":false,"tag_name":"v3.0.0","assets":[{"name":"CatCursorCompact-Offline-Setup-x64.zip","size":95576244,"state":"uploaded","browser_download_url":"https://github.com/Jonarella09/cat-cursor-compact/releases/download/v3.0.0/CatCursorCompact-Offline-Setup-x64.zip","digest":"sha256:DIGEST"}]}
        """;
        var json=template.Replace("DIGEST",Known3);
        Asset Parse(string s){using var d=JsonDocument.Parse(s);return ReadAsset(d.RootElement,new Version(3,0,0),Bundle);}
        Require(Parse(json).Hash==Known3,"Expected 3.0.0");
        foreach(var bad in new[]{"../Cat.exe","C:/folder","\\\\computer\\file","a/../b","a/CON.txt","a/stream:data","/tmp","a./file","a\\b","a//b"})
            Reject(()=>SafePath(AppContext.BaseDirectory,bad));
        foreach(var bad in new[]{json.Replace("false","true"),json.Replace("github.com","example.com"),json.Replace(Known3,new string('1',64)),json.Replace("95576244","0"),json.Replace("v3.","v4."),json.Replace("uploaded","processing")})Reject(()=>Parse(bad));
        Require(!Supports(new StableRelease(new Version(3,0,0),"v3.0.0","elsewhere/repo",Bundle))&&Supports(new StableRelease(new Version(3,0,0),"v3.0.0",StableRelease.Official,Bundle)),"Official source selection");
        var patch=new Version(5,0,2);
        var patchJson=json.Replace("v3.0.0","v5.0.2").Replace(Bundle,StableRelease.Package(patch));
        Asset Patch(string s){using var d=JsonDocument.Parse(s);return ReadAsset(d.RootElement,patch,StableRelease.Package(patch));}
        Require(Patch(patchJson).Url.AbsolutePath.EndsWith("/v5.0.2/CatCursor-5.0.2-Setup-x64.zip"),"Wrong patch URL.");
        Reject(()=>Patch(patchJson.Replace("5.0.2","5.0.1")));
        Reject(()=>Patch(patchJson.Replace("5.0.2-Setup","5.0.1-Setup")));
        Reject(()=>Patch(patchJson.Replace("sha256:","sha1:")));
        Reject(()=>Patch(patchJson.Replace("github.com","example.com")));
        Console.WriteLine($"{count} malformed paths and release records rejected. Official release accepted.");
        return 0;
    }
}
