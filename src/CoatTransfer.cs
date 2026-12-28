using System.Text.Json;

// Prepare a data-only snapshot on an explicit official ZIP download.
// Never carry the renderer, brush cache, update address or executable paths.
internal static class CoatTransfer
{
    // Older handoffs omit the last three fields. Keep their format readable.
    sealed record Snapshot(int Format,int FromMajor,Pattern? Cat,Preferences? Appearance,Rules? Rules,string? Theme,bool UpdatesOff,
        RotationPlan? Rotation=null,bool ImportantAlerts=false,byte[]? Library=null);
    static int Major=>typeof(Program).Assembly.GetName().Version!.Major;
    static string Pending=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cat Cursor Compact","Next update.json");
    const string LibraryName="My Cats/Library.json";
    static readonly string[] Names=["My cat.json","Appearance.json","App rules.json","Theme.txt","Automatic updates.off",
        RotationPlan.FileName,"Important alerts.on",LibraryName];
    static bool Present(string path){
        try{
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Choose a local settings folder without links.");
            return true;
        }catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    static bool HasData(string root){
        Present(Path.Combine(root,"My Cats"));
        return Names.Any(n=>Present(Path.Combine(root,n)));
    }
    static T Read<T>(string path,int limit) where T:class {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(file.Length<=0||file.Length>limit)throw new InvalidDataException("The file size is invalid.");
        return JsonSerializer.Deserialize<T>(file)??throw new InvalidDataException("The file is empty.");
    }
    static Pattern ReadCat(string path){
        var cat=Read<Pattern>(path,1048575);
        if(!cat.Valid)throw new InvalidDataException("Invalid cat design.");
        return cat;
    }
    static void Atomic(string path,byte[] bytes,bool replace=false){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))f.Write(bytes);
            File.Move(temp,path,replace);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static string? Install(Pattern p,string dest,bool replace){
        if(!p.Valid)throw new InvalidDataException();
        string? backup=null;
        if(File.Exists(dest)){
            if(!replace)throw new IOException("A design already exists.");
            backup=Path.Combine(Path.GetDirectoryName(dest)!,"My cat "+DateTime.Now.ToString("yyyy-MM-dd HHmmss fff")+".json");
            File.Copy(dest,backup,false);
        }
        Atomic(dest,JsonSerializer.SerializeToUtf8Bytes(p),backup!=null);
        return backup;
    }
    internal static bool ApplyDesign(IWin32Window owner,Pattern design){
        using var studio=new Mutex(true,@"Local\CatCursorStudio_68F90817",out var free);
        if(!free){MessageBox.Show(owner,"Save and close Coat Studio first.","Finish editing");return false;}
        try{
            Install(design,Pattern.Location,File.Exists(Pattern.Location));
            return true;
        }finally{studio.ReleaseMutex();}
    }
    internal static bool Pick(IWin32Window owner,out Pattern? cat){
        cat=null;
        using var picker=new OpenFileDialog{Title="Open My cat.json from the old App folder",Filter="Cat designs (*.json)|*.json",CheckFileExists=true,RestoreDirectory=true};
        if(picker.ShowDialog(owner)!=DialogResult.OK)return false;
        using var studio=new Mutex(true,@"Local\CatCursorStudio_68F90817",out var free);
        if(!free){MessageBox.Show(owner,"Save and close Coat Studio before importing a design.","Coat Studio is open");return false;}
        try{
            var p=ReadCat(picker.FileName);
            bool replace=File.Exists(Pattern.Location);
            if(replace&&MessageBox.Show(owner,"Replace My cat? A dated backup of your current design will stay in the App folder.","Import coat",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return false;
            Install(p,Pattern.Location,replace);cat=p;return true;
        }catch(Exception e)when(Recoverable(e)){
            MessageBox.Show(owner,"Choose a valid My cat.json and make sure the new App folder is writable. Your current coat was kept.","Couldn’t import the coat",MessageBoxButtons.OK,MessageBoxIcon.Warning);return false;
        }finally{studio.ReleaseMutex();}
    }
    static bool Recoverable(Exception e)=>e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException;
    static Snapshot Validate(Snapshot data){
        if(data.Appearance?.Skin==nameof(Coat.Custom)&&data.Cat==null)
            throw new InvalidDataException("The saved custom coat is missing.");
        if(data.Cat is {Valid:false}||data.Theme is not(null or "Light" or "Dark" or "System"))
            throw new InvalidDataException("Check the saved design and theme.");
        if(data.Rules!=null)Rules.Validate(data.Rules);
        return data;
    }
    static Snapshot Capture(string root,int major){
        string F(int i)=>Path.Combine(root,Names[i]);
        string? theme=null;
        if(Present(F(3))){
            if(new FileInfo(F(3)).Length>64)throw new InvalidDataException("Check Theme.txt.");
            theme=File.ReadAllText(F(3)).Trim();
        }
        return Validate(new(1,major,Present(F(0))?ReadCat(F(0)):null,Present(F(1))?Read<Preferences>(F(1),4095):null,
            Present(F(2))?Rules.Load(F(2)):null,theme,Present(F(4)),RotationPlan.Load(root),Present(F(6)),CatLibrary.TransferBytes(root)));
    }
    // Compare the validated library separately to avoid expanding it into two large Base64 strings.
    static bool Same(Snapshot a,Snapshot b)=>a.Library.AsSpan().SequenceEqual(b.Library)&&
        JsonSerializer.Serialize(a with{Library=null})==JsonSerializer.Serialize(b with{Library=null});
    // This transaction is local to two application directories. It never requires a
    // browser handoff. Accept an earlier handoff only if every setting still matches.
    internal static void Migrate(string old,string target,Version previous,Version next,string? handoff=null){
        int from=previous.Major;
        if(next<=previous||HasData(target))throw new IOException("A fresh version folder is required.");
        var current=Capture(old,from);
        var data=current;
        try{
            var prior=Offer(handoff??Pending,target,next.Major);
            if(prior!=null&&Same(prior,current))data=prior;
        }catch(Exception e)when(Recoverable(e)){}
        Restore(data,target,old);
    }
    static void CopyWorkspace(string old,string target,List<string> created){
        foreach(var (name,limit) in new[]{("Last important alert.txt",64),("Studio draft.json",1048576),
            ("Update history.txt",65536),("Update workspace.txt",511)}){
            string source=Path.Combine(old,name),dest=Path.Combine(target,name);
            if(!Present(source))continue;
            if(new FileInfo(source).Length>limit)throw new InvalidDataException("Check the size of "+name+".");
            File.Copy(source,dest,false);
            created.Add(dest);
        }
    }
    internal static void Confirm(string old,string target,int from){
        if(!Same(Capture(old,from),Capture(target,from)))
            throw new IOException("The saved coat or settings changed during transfer.");
    }
    internal static bool Prepare(){
        try{
            var data=Capture(AppContext.BaseDirectory,Major);
            Directory.CreateDirectory(Path.GetDirectoryName(Pending)!);
            Atomic(Pending,JsonSerializer.SerializeToUtf8Bytes(data),true);return true;
        }catch(Exception e)when(Recoverable(e)){return false;}
    }
    static Snapshot? Offer(string file,string root,int major){
        if(!Present(file)||HasData(root))return null;
        // 32 MiB library encoded as Base64 plus rules, active coat and rotation.
        var data=Read<Snapshot>(file,56*1024*1024);
        if(data.Format!=1||data.FromMajor<1||data.FromMajor>=major)return null;
        return Validate(data);
    }
    static void Restore(Snapshot data,string root,string? old=null){
        if(HasData(root))throw new IOException("A fresh version folder is required.");
        var created=new List<string>();
        void Save(int i,byte[] bytes,int limit){
            if(bytes.Length>limit)throw new InvalidDataException();
            var path=Path.Combine(root,Names[i]);Atomic(path,bytes);created.Add(path);
        }
        try{
            if(data.Cat!=null)Save(0,JsonSerializer.SerializeToUtf8Bytes(data.Cat),1048575);
            if(data.Appearance!=null)Save(1,JsonSerializer.SerializeToUtf8Bytes(data.Appearance),4095);
            if(data.Rules!=null)Save(2,JsonSerializer.SerializeToUtf8Bytes(data.Rules),4194304);
            if(data.Theme!=null)Save(3,System.Text.Encoding.UTF8.GetBytes(data.Theme),64);
            if(data.UpdatesOff)Save(4,[],0);
            if(data.Rotation!=null){
                data.Rotation.Save(root,false);
                created.Add(Path.Combine(root,RotationPlan.FileName));
            }
            if(data.ImportantAlerts)Save(6,"1"u8.ToArray(),32);
            if(data.Library!=null){
                CatLibrary.ValidateTransfer(data.Library);
                var folder=Path.Combine(root,"My Cats");
                Present(folder);
                Directory.CreateDirectory(folder);
                Save(7,data.Library,32<<20);
            }
            if(old!=null){
                CopyWorkspace(old,root,created);
                Confirm(old,root,data.FromMajor);
            }
        }catch{
            foreach(var path in created)File.Delete(path);
            throw;
        }
    }
    // A fresh ZIP can be unpacked into a different folder. Read only the
    // registered copy's data and require consent before switching the path.
    static (WindowsStartup.Entry Entry,int Version)? PreviousCopy(){
        try{
            var previous=WindowsStartup.User.Get();
            if(previous==null||previous.Is(WindowsStartup.Executable)||!File.Exists(previous.Path))return null;
            var info=System.Diagnostics.FileVersionInfo.GetVersionInfo(previous.Path);
            if(info.ProductName!="Cat Cursor Compact"||info.FileMajorPart<2||info.FileMajorPart>Major)return null;
            return (previous,info.FileMajorPart);
        }catch(Exception e)when(WindowsStartup.Recoverable(e)||e is System.ComponentModel.Win32Exception){return null;}
    }
    static Snapshot FromRegisteredCopy(WindowsStartup.Entry previous,int major){
        string old=Path.GetDirectoryName(previous.Path)!;
        return Capture(old,major);
    }
    static void SwitchCopy(WindowsStartup startup,WindowsStartup.Entry previous,string next,Snapshot data){
        var old=Path.GetDirectoryName(previous.Path)!;
        var target=Path.GetDirectoryName(next)!;
        if(startup.Get()!=previous)throw new IOException("Windows startup changed.");
        WindowsStartup.Check(new(next,previous.Dot));
        Restore(data,target,old);
        startup.Set(previous,new(next,previous.Dot));
    }
    internal static Pattern? OnLaunch(ref bool startDot){
        try{
            var root=AppContext.BaseDirectory;
            if(HasData(root))return null;
            var registered=PreviousCopy();
            var data=registered is { } prior?FromRegisteredCopy(prior.Entry,prior.Version):Offer(Pending,root,Major);
            if(data==null)return null;
            string prompt=registered!=null
                ?"Bring your saved cats, settings and app rules from the copy that starts with Windows? This copy will open when you sign in. The old folder stays untouched."
                :"Bring your saved cats, appearance, app rules and theme into this copy? The old folder stays untouched.";
            var answer=MessageBox.Show(prompt,"Welcome to "+BuildInfo.Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question);
            if(answer==DialogResult.Yes){
                if(registered is { } existing){
                    try{
                        SwitchCopy(WindowsStartup.User,existing.Entry,WindowsStartup.Executable,data);
                        startDot=existing.Entry.Dot;
                    }catch(Exception e)when(WindowsStartup.Recoverable(e)){
                        MessageBox.Show("The old folder is intact. Check the coat and settings here, then use Windows → Start with Windows to switch copies.\n\n"+e.Message,
                            "Transfer incomplete",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        return null;
                    }
                }else Restore(data,root);
            }
            if(registered==null||answer==DialogResult.Yes){
                try{File.Delete(Pending);}catch(Exception e)when(Recoverable(e)){}
            }
            return answer==DialogResult.Yes?data.Cat:null;
        }catch(Exception e)when(Recoverable(e)){
            MessageBox.Show("Couldn’t restore the update backup. Keep the old App folder. Use Updates → Import coat to bring back My cat.json.","Cat Cursor");
            return null;
        }
    }
    internal static int Check(string folder){
        void Assert(bool ok){if(!ok)throw new Exception("Transfer check failed");}
        string Dir(string path)=>Directory.CreateDirectory(path).FullName;
        string root=Dir(Path.Combine(folder,"transfer-"+Guid.NewGuid().ToString("N"))),old=Dir(Path.Combine(root,"Old","App"));
        DirectUpdate.TestCleanup(root);
        string source=Path.Combine(old,Names[0]),handoff=Path.Combine(root,"Next update.json");
        var cat=Pattern.Default(Coat.Tuxedo) with{Marks=[Spot.Whole(6,0x1188cc),new(0,1,17,22,3,0x123abc)]};
        cat.Save(source);
        File.WriteAllText(Path.Combine(old,Names[1]),"""{"Hz":144,"NormalSize":77,"MenuSize":58,"DotColor":123456,"ExtendedStride":true,"Skin":"Custom"}""");
        new Rules{Hidden=[new("exe:game.exe","A game","game.exe")]}.Save(Path.Combine(old,Names[2]));
        File.WriteAllText(Path.Combine(old,Names[3]),"Dark");
        File.WriteAllText(Path.Combine(old,Names[4]),"disabled");
        File.WriteAllText(Path.Combine(old,"My cat.paint"),"old cache");
        File.WriteAllText(Path.Combine(old,"Update source.txt"),"omit/source");
        var saved=File.ReadAllBytes(source);
        // A missing field must not quietly change a painted cat. Legacy files omit Fill.
        var legacy=JsonSerializer.SerializeToNode(cat with{Marks=[cat.Marks[1]]})!.AsObject();
        Assert(legacy["Marks"]![0]!["Fill"]==null);
        File.WriteAllText(source,legacy.ToJsonString());
        Assert(ReadCat(source).Marks[0]==cat.Marks[1]);
        foreach(var field in new[]{"Base","Part","X","Y","Z","Radius","Color"}){
            var broken=legacy.DeepClone().AsObject();
            Assert((field=="Base"?broken:broken["Marks"]![0]!.AsObject()).Remove(field));
            File.WriteAllText(source,broken.ToJsonString());
            try{ReadCat(source);throw new Exception("Accepted incomplete design: "+field);}catch(JsonException){}
        }
        File.WriteAllBytes(source,saved);
        Atomic(handoff,JsonSerializer.SerializeToUtf8Bytes(Capture(old,2)));
        var direct=Dir(Path.Combine(root,"Direct","App"));
        Migrate(old,direct,new Version(2,0,0),new Version(3,0,0),handoff);
        Assert(Capture(direct,3).Cat!.Marks.SequenceEqual(cat.Marks)&&Directory.GetFiles(direct).Length==5);
        var other=Dir(Path.Combine(root,"Direct changed","App"));
        File.WriteAllText(Path.Combine(old,Names[3]),"Light");
        Migrate(old,other,new Version(2,0,0),new Version(3,0,0),handoff);
        Assert(Capture(other,3).Theme=="Light"&&Capture(other,3).Cat!.Ink.SequenceEqual(cat.Ink));
        File.WriteAllText(Path.Combine(old,Names[3]),"Dark");
        try{Migrate(old,direct,new Version(2,0,0),new Version(3,0,0),handoff);throw new Exception("Replaced an existing coat");}catch(IOException){}
        Console.WriteLine("Direct transfer passed for a painted custom coat with fills, settings, stale snapshot and conflict protection.");
        // Use a private registration in memory. Test builds never touch the
        // signed-in user's Run key or launch an overlay.
        string? command=null;
        var startup=new WindowsStartup(()=>command,value=>command=value);
        string Exe(string dir)=>Path.Combine(dir,"CatCursorCompact.exe");
        var entry=new WindowsStartup.Entry(Exe(old),true);
        startup.Set(null,entry);
        Assert(command=="\""+Exe(old)+"\" --dot"&&startup.Get()==entry);
        startup.UpdateDot(Exe(direct),false);Assert(startup.Get()==entry);
        startup.UpdateDot(Exe(old),false);Assert(command=="\""+Exe(old)+"\"");
        startup.UpdateDot(Exe(old),true);Assert(startup.Get()==entry);
        string workspace="Update workspace.txt";
        File.WriteAllText(Path.Combine(old,workspace),root);
        var stage=Dir(Path.Combine(root,"New version","App"));
        Migrate(old,stage,new Version(4,0,0),new Version(5,0,0),handoff);
        var patch=Dir(Path.Combine(root,"Patch","App"));
        var current=new Version(5,0,1);
        foreach(var version in new[]{current,new Version(5,0,0),new Version(4,9,9)}){
            try{Migrate(old,patch,current,version,handoff);throw new Exception("Accepted a downgrade");}catch(IOException){}
        }
        Migrate(old,patch,current,new Version(5,0,2),handoff);
        Confirm(old,patch,5);
        Assert(ReadCat(Path.Combine(patch,Names[0])).Marks.SequenceEqual(cat.Marks)&&File.ReadAllText(Path.Combine(patch,workspace))==root);
        var minor=Dir(Path.Combine(root,"Minor","App"));
        Migrate(old,minor,current,new Version(5,1,0),handoff);
        Confirm(old,minor,5);
        Console.WriteLine("Patch and feature updates preserved custom marks, theme, rules, preferences and workspace. Rejected equal and older versions.");
        var six=Dir(Path.Combine(root,"Preview six","App"));
        Migrate(old,six,current,StableRelease.Current,handoff);
        var prefs=Capture(six,6).Appearance;
        Assert(prefs is {Hz:144,DotColor:123456,ExtendedStride:true,Skin:"Custom",NormalSize:77} && prefs.Pointer==default);
        Assert(ReadCat(Path.Combine(six,Names[0])).Marks.SequenceEqual(cat.Marks)&&File.ReadAllText(Path.Combine(six,workspace))==root);
        Console.WriteLine("Transferred a 5.0.1 fixture to 6.0.1 with the painted coat, dot color, sizes and longer stride.");
        var rollback=old+"-previous";
        Directory.Move(old,rollback);
        try{
            Directory.Move(stage,old);
            try{
                Confirm(rollback,old,4);
                Assert(startup.Get()==entry&&Capture(old,5).Appearance?.Skin=="Custom");
                Assert(File.ReadAllText(Path.Combine(old,workspace))==root);
                Assert(ReadCat(Path.Combine(old,Names[0])).Marks.SequenceEqual(cat.Marks));
            }finally{Directory.Move(old,stage);}
        }finally{Directory.Move(rollback,old);}
        Assert(startup.Get()==entry&&File.Exists(source));
        var manual=Dir(Path.Combine(root,"ZIP with spaces","App"));
        var transfer=FromRegisteredCopy(entry,4);
        try{SwitchCopy(startup,entry,Exe(direct),transfer);throw new Exception("Overwrote existing settings");}catch(IOException){}
        Assert(startup.Get()==entry);
        SwitchCopy(startup,entry,Exe(manual),transfer);
        Assert(startup.Get()==new WindowsStartup.Entry(Exe(manual),true));
        Assert(File.ReadAllText(Path.Combine(manual,workspace))==root);
        Assert(Capture(manual,5).Appearance?.Skin=="Custom");
        Confirm(old,manual,4);
        startup.Set(startup.Get(),null);
        startup.UpdateDot(Exe(manual),true);
        Assert(command==null);
        command=entry.Command+" unexpected";
        try{startup.Get();throw new Exception("Unexpected startup command accepted");}catch(InvalidDataException){}
        Console.WriteLine("Sign-in passed for dot modes, disabled startup, Direct swap, rollback, ZIP relocation and conflict handling.");
        foreach(string name in new[]{"Offline Kit/Cat Cursor Compact/App","Portable/App"}){
            string target=Dir(Path.Combine(root,name)),dest=Path.Combine(target,Names[0]);
            Assert(Offer(handoff,target,2)==null);
            Restore(Offer(handoff,target,3)!,target);
            var result=Capture(target,3);
            Assert(result.Cat!.Marks.SequenceEqual(cat.Marks)&&result.Cat.Ink.SequenceEqual(cat.Ink)&&result.Rules!.Hidden.Count==1&&result.Appearance is {ExtendedStride:true,NormalSize:77,MenuSize:58,DotColor:123456,Skin:"Custom"}&&result.Theme=="Dark"&&result.UpdatesOff);
            Assert(Directory.GetFiles(target).Length==5&&Offer(handoff,target,3)==null);
            try{Install(cat,dest,false);throw new Exception("Conflict");}catch(IOException){}
            var backup=Install(Pattern.Default(Coat.Cow),dest,true);
            Assert(ReadCat(backup!).Marks.SequenceEqual(cat.Marks)&&ReadCat(dest).Base==Coat.Cow);
            File.WriteAllText(Path.Combine(root,"invalid.json"),"""{"Base":99,"Ink":[],"Marks":[]}""");
            try{Install(ReadCat(Path.Combine(root,"invalid.json")),dest,true);throw new Exception("Invalid design");}catch(InvalidDataException){}
            Assert(ReadCat(dest).Base==Coat.Cow);
            Install(ReadCat(source),dest,true);Assert(ReadCat(dest).Marks.SequenceEqual(cat.Marks));
        }
        var conflict=Dir(Path.Combine(root,"conflict"));
        File.WriteAllText(Path.Combine(conflict,Names[1]),"Existing");
        try{Restore(Capture(old,2),conflict);throw new Exception("Conflict missed");}catch(IOException){}
        Assert(File.ReadAllText(Path.Combine(conflict,Names[1]))=="Existing"&&!File.Exists(Path.Combine(conflict,Names[0])));
        Assert(saved.AsSpan().SequenceEqual(File.ReadAllBytes(source)));
        command=null;
        foreach(var invalid in new[]{@"C:\App\..\CatCursorCompact.exe",@"C:\App:stream\CatCursorCompact.exe",
            @"\\server\share\CatCursorCompact.exe",@"C:\"+new string('x',245)+@"\CatCursorCompact.exe"}){
            try{startup.Set(null,new(invalid,true));throw new Exception("Unsafe startup path accepted");}
            catch(IOException){}
            Assert(command==null);
        }
        var fresh=Dir(Path.Combine(root,"Clean handoff","App"));
        CatLibrary.SeedRestoreTest(old);
        new RotationPlan(1,RotationMode.Daily,[Coat.Tora],["Amber"]).Save(old);
        File.WriteAllText(Path.Combine(old,"Important alerts.on"),"1");
        var full=Capture(old,6);
        var patchSix=Dir(Path.Combine(root,"6.0.1","App"));
        Migrate(old,patchSix,new Version(6,0,0),StableRelease.Current,handoff);
        Confirm(old,patchSix,6);CatLibrary.AssertRestored(patchSix);
        Assert(RotationPlan.Load(patchSix)?.Mode==RotationMode.Daily);
        Console.WriteLine("Preview to 6.0.1 retained all saved cats, favorites and daily rotation.");
        Atomic(handoff,JsonSerializer.SerializeToUtf8Bytes(full),true);
        Restore(Offer(handoff,fresh,7)!,fresh);
        Confirm(old,fresh,6);
        CatLibrary.AssertRestored(fresh);
        Assert(RotationPlan.Load(fresh)?.Mode==RotationMode.Daily&&command==null);
        RotationPlan.Off.Save(fresh);
        try{Confirm(old,fresh,6);throw new Exception("Missed a rotation change");}catch(IOException){}
        var retry=Dir(Path.Combine(root,"Retry transfer","App"));
        File.WriteAllText(Path.Combine(retry,workspace),"existing workspace");
        startup.Set(null,entry);
        try{SwitchCopy(startup,entry,Exe(retry),full);throw new Exception("Overwrote a workspace");}catch(IOException){}
        Assert(startup.Get()==entry&&!HasData(retry)&&File.ReadAllText(Path.Combine(retry,workspace))=="existing workspace");
        File.Delete(Path.Combine(retry,workspace));
        Atomic(handoff,JsonSerializer.SerializeToUtf8Bytes(full with{Cat=null}),true);
        try{Offer(handoff,retry,7);throw new Exception("Missing custom coat accepted");}catch(InvalidDataException){}
        try{Restore(full with{Library="null"u8.ToArray()},retry);throw new Exception("Invalid shelf accepted");}catch(InvalidDataException){}
        Assert(!HasData(retry));
        SwitchCopy(startup,entry,Exe(retry),full);
        CatLibrary.AssertRestored(retry);
        Assert(startup.Get()?.Is(Exe(retry))==true);
        Console.WriteLine("Saved cats, favorites, rotation and alerts transferred. Startup stayed off for a portable handoff. Recovered from conflicts and incomplete data.");
        Console.WriteLine("Portable and prepared folders passed. Major gating, manual import, fills, strokes, preferences, exclusions, theme, opt-out, backup, invalid data, conflict rollback and cache exclusion.");
        return 0;
    }
}

internal static partial class CatLibrary {
    // Transfer the exact data-only shelf, including favorites and version history.
    // Revalidate untrusted download handoffs before writing anything to My Cats.
    internal static void ValidateTransfer(byte[] bytes){
        if(bytes.Length is 0 or >MaxLibrary)throw new InvalidDataException("Check the My Cats file size.");
        Validate(JsonSerializer.Deserialize<Shelf>(bytes,Strict)??throw new InvalidDataException("Invalid My Cats library."));
    }
    internal static byte[]? TransferBytes(string root){
        var shelf=new Library(root);
        if(!Exists(shelf.Folder)||!Exists(shelf.FileName))return null;
        using var source=new FileStream(shelf.FileName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(source.Length is 0 or >MaxLibrary)throw new InvalidDataException("Check the My Cats file size.");
        var data=new byte[(int)source.Length];
        source.ReadExactly(data);
        ValidateTransfer(data);
        return data;
    }
}
