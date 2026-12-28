using System.Diagnostics;
using System.Text.Json;

internal static partial class DirectUpdate
{
    const string Receipt="Installed files.json";
    internal static void WriteInventory(string root,List<Entry> files){
        using var output=new FileStream(Path.Combine(root,Receipt),FileMode.CreateNew,FileAccess.Write);
        JsonSerializer.Serialize(output,files.ToDictionary(f=>f.Name,f=>new object[]{f.Length,f.Digest}));
    }

    static bool PlainDirectory(string path)=>Directory.Exists(path)&&
        (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    static bool PlainParents(string root,string path){
        for(var p=Path.GetDirectoryName(path);p!=null;p=Path.GetDirectoryName(p)){
            if(!PlainDirectory(p))return false;
            if(string.Equals(p,root,StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }

    // The receipt cannot authorize a new path. Only shipped names in the compiled
    // inventory, still containing the installed bytes, are eligible for removal.
    static HashSet<string> CurrentNames(){
        using var stream=typeof(DirectUpdate).Assembly.GetManifestResourceStream("CatCursor.CurrentNames")!;
        return new(JsonSerializer.Deserialize<string[]>(stream)!,StringComparer.OrdinalIgnoreCase);
    }
    static int Reclaim(string backup){
        string receipt=Path.Combine(backup,Receipt);
        if(!PlainDirectory(backup)||!File.Exists(receipt)||new FileInfo(receipt).Length>1024*1024||
           (File.GetAttributes(receipt)&FileAttributes.ReparsePoint)!=0)return 0;
        using var inventory=typeof(DirectUpdate).Assembly.GetManifestResourceStream("CatCursor.ReleaseFiles")!;
        using var known=JsonDocument.Parse(inventory);
        using var data=JsonDocument.Parse(File.ReadAllText(receipt));
        var dirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int removed=0;
        bool complete=true;
        var approved=CurrentNames();
        foreach(var file in known.RootElement.EnumerateObject())approved.Add(file.Name);
        foreach(string name in approved){
            if(!data.RootElement.TryGetProperty(name,out var value))continue;
            string path=SafePath(backup,name);
            try{
                if(!PlainParents(backup,path)||!File.Exists(path))continue;
                var entry=new Entry(name,value[0].GetInt64(),value[1].GetString()??"");
                if(!entry.Match(path)){complete=false;continue;}
                File.Delete(path);
                removed++;
                for(string? dir=Path.GetDirectoryName(path);dir!=null&&dir!=backup;dir=Path.GetDirectoryName(dir))dirs.Add(dir);
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){complete=false;}
        }
        if(complete)File.Delete(receipt);
        // Never recurse into unknown files, custom designs, links or saved settings.
        foreach(string dir in dirs.OrderByDescending(d=>d.Length).Append(backup)){
            try{if(PlainDirectory(dir)&&!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir,false);}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
        return removed;
    }

    // The old worker still runs from a separate folder. Only after a successful
    // restart can the new copy retire it and trim this transaction's rollback.
    static void FinishLater(string root,string backup){
        if(!Shadow(AppContext.BaseDirectory))return;
        try{
            var dir=Path.Combine(root,"App");
            string nonce=backup[(root.Length+".previous-".Length)..];
            using var ready=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CatCursorFinish_"+Environment.ProcessId+"_"+nonce);
            using var cleaner=Process.Start(Tool(Path.Combine(dir,ExeName),dir,"--finish-update",Environment.ProcessId.ToString(),nonce));
            if(!ready.WaitOne(6000))RetireLater(backup);
        }catch{RetireLater(backup);}
    }
    internal static int Finish(int id,string nonce){
        if(!Guid.TryParseExact(nonce,"N",out _))return 2;
        try{
            using var ready=EventWaitHandle.OpenExisting(@"Local\CatCursorFinish_"+id+"_"+nonce);
            using var worker=Process.GetProcessById(id);
            string folder=Path.GetDirectoryName(worker.MainModule!.FileName)!;
            string app=Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            string root=Directory.GetParent(app)!.FullName;
            string backup=root+".previous-"+nonce;
            string before=Path.Combine(backup,"App");
            if(!Shadow(folder)||!PlainDirectory(folder)||!PlainDirectory(backup)||!PlainDirectory(before)||
                !PlainDirectory(app)||!PlainDirectory(root)||Path.GetFileName(app)!="App"||
                Hash(Path.Combine(before,ExeName))!=Hash(worker.MainModule.FileName)||
                Hash(Path.Combine(before,"CatCursorCompact.dll"))!=Hash(Path.Combine(folder,"CatCursorCompact.dll")))return 2;
            ready.Set();
            if(!worker.WaitForExit(30000)||worker.ExitCode!=0)return 2;
            CleanEngine(folder,before);
            using var current=Process.GetProcessById(Active());
            if(!AppPath(current).Equals(app,StringComparison.OrdinalIgnoreCase)||current.HasExited)return 2;
            Read(current.Id);
            Reclaim(backup);
            return 0;
        }catch{return 1;} // A locked or damaged receipt must never compromise the new copy.
    }

    // Exercise the production staging and reclamation paths in a fresh sandbox.
    // The running app is read-only input. All writes are below a random directory.
    internal static int InventoryTest(){
        string source=Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!.FullName;
        var items=new List<Entry>();
        using var data=JsonDocument.Parse(File.ReadAllText(Path.Combine(source,Receipt)));
        foreach(var p in data.RootElement.EnumerateObject())
            items.Add(new Entry(p.Name,p.Value[0].GetInt64(),p.Value[1].GetString()!));
        var expected=CurrentNames();
        Require(expected.Count==items.Count&&expected.SetEquals(items.Select(e=>e.Name))&&
            items.All(e=>e.Match(SafePath(source,e.Name))),"Incomplete test inventory.");
        var sandbox=Directory.CreateTempSubdirectory("CatUpdateInventory-");
        var staged=MakeStage(Path.Combine(sandbox.FullName,"Empty"),source,items,(_,_)=>{},default);
        var old=Path.Combine(sandbox.FullName,"Cat Cursor Compact.previous-"+Guid.NewGuid().ToString("N"));
        Directory.Move(staged,old);
        var save=Path.Combine(old,"App","My cat.json");
        File.WriteAllText(save,"personal file");
        var removed=Reclaim(old);
        Require(removed==items.Count&&File.ReadAllText(save)=="personal file"&&
            Directory.EnumerateFiles(old,"*",SearchOption.AllDirectories).Single()==save,"Cleanup mismatch.");
        Console.WriteLine($"Verified and reclaimed {removed} program files from a temporary copy. Kept its personal file.");
        return 0;
    }
    internal static void TestCleanup(string parent){
        string folder=Directory.CreateDirectory(Path.Combine(parent,"cleanup-"+Guid.NewGuid().ToString("N"))).FullName;
        string app=Directory.CreateDirectory(Path.Combine(folder,"App")).FullName;
        Entry Sample(string name,string body){
            string path=SafePath(folder,name);
            File.WriteAllText(path,body);
            return new(name,new FileInfo(path).Length,Hash(path));
        }
        var files=new List<Entry>{Sample("App/CatCursorCompact.dll","release file"),Sample("App/CatCursorCompact.exe","original"),
            Sample("App/CoatMap.bin","coat map"),Sample("App/CoatOrigins.bin","origin map"),Sample("App/FineMap.bin","detail map"),
            Sample("App/My cat.json","custom"),Sample("App/other.txt","unrelated")};
        if(Reclaim(folder)!=0)throw new Exception("Missing receipt accepted");
        WriteInventory(folder,files);
        File.WriteAllText(Path.Combine(app,ExeName),"modified");
        if(Reclaim(folder)!=4||File.Exists(Path.Combine(app,"CatCursorCompact.dll"))||
            new[]{"CoatMap.bin","CoatOrigins.bin","FineMap.bin"}.Any(name=>File.Exists(Path.Combine(app,name)))||
            File.ReadAllText(Path.Combine(app,ExeName))!="modified"||
            File.ReadAllText(Path.Combine(app,"My cat.json"))!="custom"||
            File.ReadAllText(Path.Combine(app,"other.txt"))!="unrelated")throw new Exception("Receipt cleanup failed");
        Console.WriteLine("Cleanup reclaimed all three legacy coat maps and the matching app file. Protected modified, custom and unlisted files.");
    }
}
