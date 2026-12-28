using System.IO.Compression;
using System.Text.Json;

internal static partial class OwnerTools {
    const string Pending="Restore next start.zip";
    internal static void RequireNoRestore(string root){
        if(Present(Path.Combine(root,Pending)))
            throw new IOException("Restart Cat Cursor to finish or discard the pending restore first.");
    }
    static void PickBackup(IWin32Window owner,string root){
        using var pick=new OpenFileDialog{Filter="Cat Cursor settings (*.zip)|*.zip",CheckFileExists=true,Title="Restore a backup",RestoreDirectory=true};
        if(pick.ShowDialog(owner)!=DialogResult.OK)return;
        try{
            var path=Path.Combine(root,Pending);
            RequireNoRestore(root);
            using var source=new FileStream(pick.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(source.Length>45*1024*1024)throw new InvalidDataException("Choose a Cat Cursor backup smaller than 45 MB.");
            using var validated=ValidatedBackup.Open(root,source);
            if(MessageBox.Show(owner,"Restore this backup next time you open Cat Cursor? Save and close Coat Studio, close Settings and exit from the tray first. You can confirm or cancel when the app starts.","Restore settings",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            source.Position=0;
            // Publish only a complete archive, including if Cat Cursor is interrupted mid-copy.
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var dest=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    source.CopyTo(dest);dest.Flush(true);
                }
                File.Move(temp,path,false);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }catch(Exception e)when(Recoverable(e)||e is JsonException or ArgumentException){
            MessageBox.Show(owner,e.Message,"Couldn’t queue this backup",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    // Never extract archive paths. Match unique names and per-file limits first.
    sealed class ValidatedBackup:IDisposable {
        public readonly string Stage;
        readonly List<string> received=[];
        ValidatedBackup(string parent){
            Stage=Path.Combine(parent,".restore-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Stage);
        }
        public static ValidatedBackup Open(string root,Stream stream){
            var result=new ValidatedBackup(root);
            try{
                using var zip=new ZipArchive(stream,ZipArchiveMode.Read,true);
                if(zip.Entries.Count==0||zip.Entries.Count>Saved.Length)throw new InvalidDataException("Choose a ZIP from Tools → Back up settings.");
                bool custom=false;
                foreach(var entry in zip.Entries){
                    var (name,max)=Saved.FirstOrDefault(k=>k.Name==entry.FullName);
                    if(name==null||entry.Length>max||result.received.Contains(name))throw new InvalidDataException("Unexpected or duplicated backup file.");
                    string path=Path.Combine(result.Stage,name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var input=entry.Open();
                    var data=new byte[(int)entry.Length];input.ReadExactly(data);
                    if(input.ReadByte()!=-1)throw new InvalidDataException("Invalid length.");
                    File.WriteAllBytes(path,data);result.received.Add(name);
                    // Match the readers' exclusive file size limits, or the next launch would silently use defaults.
                    if(name=="My cat.json"&&(data.Length>=max||JsonSerializer.Deserialize<Pattern>(data)?.Valid!=true))
                        throw new InvalidDataException("Invalid design.");
                    if(name=="Appearance.json"){
                        if(data.Length>=max||JsonSerializer.Deserialize<Preferences>(data) is not { } prefs)
                            throw new InvalidDataException("Invalid preferences.");
                        if(!new DotLook(prefs.DotAppearance).Valid||(uint)prefs.DotColor>0xffffff)throw new InvalidDataException("Check your pointer style.");
                        custom=prefs.Skin==nameof(Coat.Custom);
                    }
                    if(name=="App rules.json")Rules.Load(path);
                    if(name==RotationPlan.FileName)RotationPlan.Load(result.Stage);
                    if(name=="My Cats/Library.json")CatLibrary.ValidateBackup(result.Stage);
                    if(name=="Theme.txt"&&File.ReadAllText(path).Trim() is not ("Light" or "Dark" or "System"))throw new InvalidDataException("Unknown theme.");
                }
                if(custom&&!result.received.Contains("My cat.json"))
                    throw new InvalidDataException("This backup selects a custom coat but is missing My cat.json.");
                return result;
            }catch{result.Dispose();throw;}
        }
        public bool TryApply(string root,string studioName=@"Local\CatCursorStudio_68F90817",string settingsName=@"Local\CatCursorAppRules_68F90817"){
            // Both editors check whether their named mutex already exists. Keep
            // both names reserved until placement or rollback has finished.
            using var studio=new Mutex(false,studioName,out var studioFree);
            if(!studioFree)return false;
            using var settings=new Mutex(false,settingsName,out var settingsFree);
            if(!settingsFree)return false;
            string keep=Path.Combine(root,"Before restore "+Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(keep);
            var moved=new List<string>();var placed=new List<string>();
            try{
                Present(Path.Combine(root,"My Cats"));
                foreach(var (name,_) in Saved){
                    string current=Path.Combine(root,name);
                    if(!Present(current))continue;
                    string archive=Path.Combine(keep,name);
                    Directory.CreateDirectory(Path.GetDirectoryName(archive)!);
                    File.Move(current,archive,false);moved.Add(name);
                }
                foreach(var name in received){
                    var dest=Path.Combine(root,name);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Move(Path.Combine(Stage,name),dest,false);placed.Add(name);
                }
                return true;
            }catch(Exception failure){
                if(!UndoRestore(root,Stage,keep,placed,moved))
                    throw new IOException("Some previous files could not be put back. Check the App folder and the originals left in\n\n"+keep+"\n\n"+failure.Message,failure);
                throw;
            }
        }
        public void Dispose(){
            try{
                foreach(var name in received)File.Delete(Path.Combine(Stage,name));
                var lib=Path.Combine(Stage,"My Cats");if(Directory.Exists(lib))Directory.Delete(lib,false);
                Directory.Delete(Stage,false);
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
    }
    // A collision on one path must not strand the rest of the previous settings.
    static bool UndoRestore(string root,string stage,string keep,List<string> placed,List<string> moved){
        bool complete=true;
        void MoveBack(string from,string to,string name){
            try{
                if(name.Contains('/')){
                    Present(Path.Combine(from,"My Cats"));
                    Present(Path.Combine(to,"My Cats"));
                }
                string source=Path.Combine(from,name);
                Present(source);
                File.Move(source,Path.Combine(to,name),false);
            }catch(Exception e)when(Recoverable(e)){complete=false;}
        }
        foreach(var name in placed)MoveBack(root,stage,name);
        foreach(var name in moved)MoveBack(keep,root,name);
        return complete;
    }
    internal static bool RestoreOnLaunch(out bool hadPending){
        var app=AppContext.BaseDirectory;var path=Path.Combine(app,Pending);
        hadPending=File.Exists(path);
        if(!hadPending)return false;
        bool applying=false,applied=false;
        try{
            if(!Present(path)||new FileInfo(path).Length>45*1024*1024)throw new InvalidDataException("Check your pending backup.");
            using(var stream=File.OpenRead(path))
            using(var plan=ValidatedBackup.Open(app,stream)){
                if(MessageBox.Show("Restore saved designs and settings now? Files missing from the backup will return to defaults. Keep the current files under Before restore. Choose No to cancel the request.","Restore settings",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                    applying=true;
                    if(!plan.TryApply(app)){
                        MessageBox.Show("Your backup is still queued. Save and close Coat Studio and Settings, then exit Cat Cursor from the tray and reopen it.",
                            "Restore postponed",MessageBoxButtons.OK,MessageBoxIcon.Information);
                        return false;
                    }
                    applied=true;
                    stream.Dispose();File.Delete(path);return true;
                }
            }
            File.Delete(path);
        }catch(Exception ex)when(Recoverable(ex)||ex is ArgumentException or JsonException){
            string reason=applied?"Settings were restored. The pending ZIP could not be removed.":ex.Message;
            string next=applying&&!applied?"The backup is still queued. Reopen Cat Cursor to retry or cancel.":"Move Restore next start.zip out of App before retrying.";
            MessageBox.Show(reason+"\n\n"+next,
                applied?"Restore complete":"Restore stopped",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        return applied;
    }
    static void TestRestore(string scratch){
        string path=Directory.CreateDirectory(Path.Combine(scratch,"restore-"+Guid.NewGuid().ToString("N"))).FullName;
        var theme=Path.Combine(path,"Theme.txt");File.WriteAllText(theme,"Dark");
        var expectedStyle=DotLook.Create(10,4,19,0x68b1de,true).Packed;
        var file=Path.Combine(path,"Appearance.json");
        File.WriteAllText(file,JsonSerializer.Serialize(new Preferences(Behavior:2,DotColor:0x13bfda,DotAppearance:expectedStyle)));
        CatLibrary.SeedRestoreTest(path);using var stream=new MemoryStream(Backup(path));
        File.WriteAllText(theme,"Light");
        string studio=@"Local\CatCursorStudioTest_"+Guid.NewGuid().ToString("N"),settings=studio+"_Settings";
        using(var plan=ValidatedBackup.Open(path,stream)){
            foreach(var name in new[]{studio,settings}){
                using var writer=new Mutex(false,name);
                if(plan.TryApply(path,studio,settings)||Directory.GetDirectories(path,"Before restore *").Length!=0||File.ReadAllText(theme)!="Light")
                    throw new Exception("Restore ran while an editor was open");
            }
            if(!plan.TryApply(path,studio,settings))throw new Exception("Restore stayed blocked after editors closed");
        }
        if(File.ReadAllText(theme)!="Dark"||File.ReadAllText(Path.Combine(Directory.GetDirectories(path,"Before restore *").Single(),"Theme.txt"))!="Light")
            throw new Exception("Restore failed");
        var style=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file));
        if(style?.DotAppearance!=expectedStyle||style.DotColor!=0x13bfda)throw new Exception("Pointer style did not survive restore");
        CatLibrary.AssertRestored(path);using var bad=new MemoryStream();
        using(var zip=new ZipArchive(bad,ZipArchiveMode.Create,true))zip.CreateEntry("../user.txt");
        bad.Position=0;
        try{using var ignored=ValidatedBackup.Open(path,bad);throw new Exception("Unknown file accepted");}catch(InvalidDataException){}
        foreach(var prefs in new[]{"""{"Skin":"Custom"}""","""{"DotAppearance":-1}""","{}".PadRight(4096)}){
            using var incomplete=new MemoryStream();
            using(var zip=new ZipArchive(incomplete,ZipArchiveMode.Create,true)){
                using var output=zip.CreateEntry("Appearance.json").Open();
                output.Write(System.Text.Encoding.UTF8.GetBytes(prefs));
            }
            incomplete.Position=0;
            try{using var ignored=ValidatedBackup.Open(path,incomplete);throw new Exception("Incomplete backup accepted");}
            catch(InvalidDataException){}
        }
        if(Directory.GetDirectories(path,".restore-*").Length!=0||File.ReadAllText(theme)!="Dark")
            throw new Exception("Failed validation changed settings");
        CatLibrary.AssertRestored(path);
        RequireNoRestore(path);
        var queued=Path.Combine(path,Pending);
        File.WriteAllBytes(queued,stream.ToArray());
        try{RequireNoRestore(path);throw new Exception("Queued restore overlooked");}catch(IOException){}
        if(!File.ReadAllBytes(queued).SequenceEqual(stream.ToArray()))throw new Exception("Queued restore changed");
        // A locked or recreated file must not prevent recovery on other paths.
        var conflict=Directory.CreateDirectory(Path.Combine(path,"collision")).FullName;
        var stage=Directory.CreateDirectory(Path.Combine(conflict,"stage")).FullName;
        var keep=Directory.CreateDirectory(Path.Combine(conflict,"keep")).FullName;
        const string first="Appearance.json",second="Theme.txt";
        File.WriteAllText(Path.Combine(stage,first),"occupied");
        foreach(string name in new[]{first,second}){
            File.WriteAllText(Path.Combine(conflict,name),"new");
            File.WriteAllText(Path.Combine(keep,name),"original");
        }
        if(UndoRestore(conflict,stage,keep,[first,second],[first,second])||
           File.ReadAllText(Path.Combine(conflict,first))!="new"||File.ReadAllText(Path.Combine(keep,first))!="original"||
           File.ReadAllText(Path.Combine(conflict,second))!="original"||File.ReadAllText(Path.Combine(stage,second))!="new")
            throw new Exception("Rollback did not isolate a file conflict");
        Console.WriteLine("Deferred restore while editors were open and recovered unaffected files after a collision.");
        Console.WriteLine("Restored preferences and kept the previous copy. Rejected unknown files, missing custom coats and unusable preferences.");
    }
}
