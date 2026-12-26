using System.Text.Json;

// Prepare a small, data-only snapshot on an explicit official ZIP download.
// Never carry the renderer, brush cache, update address or executable paths.
internal static class CoatTransfer
{
    sealed record Snapshot(int Format,int FromMajor,Pattern? Cat,Preferences? Appearance,Rules? Rules,string? Theme,bool UpdatesOff);
    static int Major=>typeof(Program).Assembly.GetName().Version!.Major;
    static string Pending=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Cat Cursor Compact","Next update.json");
    static readonly string[] Names=["My cat.json","Appearance.json","App rules.json","Theme.txt","Automatic updates.off"];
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
    static Snapshot Capture(string root,int major){
        string F(int i)=>Path.Combine(root,Names[i]);
        string? theme=File.Exists(F(3))&&new FileInfo(F(3)).Length<64?File.ReadAllText(F(3)).Trim():null;
        return new(1,major,File.Exists(F(0))?ReadCat(F(0)):null,File.Exists(F(1))?Read<Preferences>(F(1),4095):null,
            File.Exists(F(2))?Rules.Load(F(2)):null,theme is "Light" or "Dark" or "System"?theme:null,File.Exists(F(4)));
    }
    // This transaction is local to two application directories. It never requires a
    // browser handoff. Accept an earlier handoff only if every setting still matches.
    internal static void Migrate(string old,string target,int from,int next,string? handoff=null){
        if(next<=from||Names.Any(n=>File.Exists(Path.Combine(target,n))))throw new IOException("A fresh version folder is required.");
        var current=Capture(old,from);
        if(current.Appearance?.Skin=="Custom"&&current.Cat==null)throw new InvalidDataException("The saved custom coat is missing.");
        if(current.Rules!=null)Rules.Validate(current.Rules);
        var data=current;
        try{
            var prior=Offer(handoff??Pending,target,next);
            if(prior!=null&&JsonSerializer.Serialize(prior)==JsonSerializer.Serialize(current))data=prior;
        }catch(Exception e)when(Recoverable(e)){}
        Restore(data,target);
        string preference=Path.Combine(old,"Update workspace.txt");
        if(File.Exists(preference)&&new FileInfo(preference).Length<512)
            File.Copy(preference,Path.Combine(target,"Update workspace.txt"));
        Confirm(old,target,from);
    }
    internal static void Confirm(string old,string target,int from){
        if(JsonSerializer.Serialize(Capture(old,from))!=JsonSerializer.Serialize(Capture(target,from)))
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
        if(!File.Exists(file)||Names.Any(n=>File.Exists(Path.Combine(root,n))))return null;
        var data=Read<Snapshot>(file,6*1024*1024);
        if(data.Format!=1||data.FromMajor<1||data.FromMajor>=major)return null;
        if(data.Cat is {Valid:false}||data.Theme is not(null or "Light" or "Dark" or "System"))throw new InvalidDataException();
        if(data.Rules!=null)Rules.Validate(data.Rules);
        return data;
    }
    static void Restore(Snapshot data,string root){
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
        }catch{
            foreach(var path in created)File.Delete(path);
            throw;
        }
    }
    internal static Pattern? OnLaunch(){
        try{
            var root=AppContext.BaseDirectory;
            var data=Offer(Pending,root,Major);
            if(data==null)return null;
            var answer=MessageBox.Show("Bring your saved coat, appearance, app rules and theme into this copy? The old folder stays untouched.","Welcome to "+BuildInfo.Product,MessageBoxButtons.YesNo,MessageBoxIcon.Question);
            if(answer==DialogResult.Yes)Restore(data,root);
            try{File.Delete(Pending);}catch(Exception e)when(Recoverable(e)){}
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
        Atomic(handoff,JsonSerializer.SerializeToUtf8Bytes(Capture(old,2)));
        var direct=Dir(Path.Combine(root,"Direct","App"));
        Migrate(old,direct,2,3,handoff);
        Assert(Capture(direct,3).Cat!.Marks.SequenceEqual(cat.Marks)&&Directory.GetFiles(direct).Length==5);
        var other=Dir(Path.Combine(root,"Direct changed","App"));
        File.WriteAllText(Path.Combine(old,Names[3]),"Light");
        Migrate(old,other,2,3,handoff);
        Assert(Capture(other,3).Theme=="Light"&&Capture(other,3).Cat!.Ink.SequenceEqual(cat.Ink));
        File.WriteAllText(Path.Combine(old,Names[3]),"Dark");
        try{Migrate(old,direct,2,3,handoff);throw new Exception("Replaced an existing coat");}catch(IOException){}
        Console.WriteLine("Direct transfer passed for a painted custom coat with fills, settings, stale snapshot and conflict protection.");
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
        Console.WriteLine("Portable and prepared folders passed. Major gating, manual import, fills, strokes, preferences, exclusions, theme, opt-out, backup, invalid data, conflict rollback and cache exclusion.");
        return 0;
    }
}
