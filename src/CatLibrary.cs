using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

// The library owns snapshots, never the live My cat.json. A share contains
// one design only. Neither names nor imported fields ever select file paths.
internal static partial class CatLibrary
{
    const int History=20, MaxName=48, MaxShare=1024*1024, MaxLibrary=32*1024*1024;
    sealed record Share(int Format,string Name,Pattern Cat);
    sealed record Revision(int Number,DateTimeOffset Saved,Pattern Cat){
        public override string ToString()=>$"Version {Number}   ·   {Saved.LocalDateTime:g}";
    }
    sealed record Entry(string Name,bool Favorite,Revision[] Versions){
        public override string ToString()=>Name;
        internal Entry Update(Pattern cat){
            var revision=new Revision(checked(Versions[0].Number+1),DateTimeOffset.UtcNow,cat);
            return this with{Versions=[revision,..Versions.Take(History-1)]};
        }
    }
    sealed record Shelf(int Format,Guid Stamp,Entry[] Cats);
    static readonly JsonSerializerOptions Strict=new(){
        // Spot has a default struct constructor. Require all coordinates explicitly.
        TypeInfoResolver=new DefaultJsonTypeInfoResolver().WithAddedModifier(info=>{
            if(info.Type==typeof(Spot))
                foreach(var field in info.Properties)field.IsRequired=field.Name!=nameof(Spot.Fill);
        }),
        MaxDepth=12,AllowDuplicateProperties=false,RespectRequiredConstructorParameters=true,
        RespectNullableAnnotations=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };
    static bool ValidName(string? name)=>name is {Length:>0 and <=MaxName}&&name==name.Trim()
        &&!name.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')
        &&name.IndexOfAny(Path.GetInvalidFileNameChars())<0;
    static bool Recoverable(Exception ex)=>ex is IOException or InvalidDataException or JsonException
        or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException;
    static void Validate(Shelf data){
        if(data.Format!=1||data.Stamp==Guid.Empty||data.Cats==null)
            throw new InvalidDataException("Check the My Cats file format.");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in data.Cats){
            if(item==null||!ValidName(item.Name)||!names.Add(item.Name)||item.Versions is not {Length:>0 and <=History})
                throw new InvalidDataException("Check the saved cat names and their history.");
            int previous=int.MaxValue;
            foreach(var v in item.Versions){
                if(v==null||v.Number<=0||v.Number>=previous||v.Cat?.Valid!=true)
                    throw new InvalidDataException("Check the saved version data.");
                previous=v.Number;
            }
        }
    }
    static bool Exists(string path){
        try{
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Choose a local file or folder without links.");
            return true;
        }catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    static T Read<T>(string path,int limit) where T:class{
        Exists(path);
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(file.Length<=0||file.Length>limit)throw new InvalidDataException("Choose a smaller, nonempty design file.");
        return JsonSerializer.Deserialize<T>(file,Strict)??throw new InvalidDataException("Choose a valid cat design.");
    }
    static void Atomic<T>(string path,T value,int limit,bool replace){
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value,Strict);
        if(bytes.Length>limit)throw new InvalidDataException("Free space in My Cats by exporting and removing unused designs.");
        string temp=Path.Combine(Path.GetDirectoryName(path)!,Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                output.Write(bytes);output.Flush(true);
            }
            File.Move(temp,path,replace);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static void CheckExtension(string path){
        if(!string.Equals(Path.GetExtension(path),".cat",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a file with the .cat extension.");
    }
    static Share Import(string path){
        CheckExtension(path);
        var share=Read<Share>(path,MaxShare);
        if(share.Format!=1||!ValidName(share.Name)||share.Cat?.Valid!=true)
            throw new InvalidDataException("Choose a .cat design exported from My Cats.");
        return share;
    }
    static void Export(string path,string name,Pattern cat){
        CheckExtension(path);
        if(!ValidName(name)||!cat.Valid)throw new InvalidDataException("Check the name and design.");
        Atomic(path,new Share(1,name,cat),MaxShare,Exists(path));
    }
    sealed class Library(string app)
    {
        internal string Folder=>Path.Combine(app,"My Cats");
        internal string FileName=>Path.Combine(Folder,"Library.json");
        Shelf data=new(1,Guid.Empty,[]);
        internal Entry[] Items=>data.Cats;
        internal bool Missing=>data.Stamp==Guid.Empty;
        internal bool ReloadRotation {get;private set;}
        internal Library Load(){
            if(Exists(Folder)&&Exists(FileName)){
                var saved=Read<Shelf>(FileName,MaxLibrary);
                Validate(saved);data=saved;
            }
            return this;
        }
        internal bool Available(string name,Entry? except=null)=>ValidName(name)
            &&!Items.Any(i=>i!=except&&string.Equals(i.Name,name,StringComparison.OrdinalIgnoreCase));
        internal string Suggest(string name){
            if(Available(name))return name;
            for(int i=2;;i++){
                string suffix=" ("+i+")";
                int cut=Math.Min(name.Length,MaxName-suffix.Length);
                if(char.IsHighSurrogate(name[cut-1]))cut--;
                string proposal=name[..cut]+suffix;
                if(Available(proposal))return proposal;
            }
        }
        internal Entry Add(string name,Pattern cat){
            var item=new Entry(name,false,[new Revision(1,DateTimeOffset.UtcNow,cat)]);
            Save([item,..Items],to:name);return item;
        }
        internal void Replace(Entry old,Entry? next){
            if(!Items.Contains(old))throw new IOException("Reopen My Cats to load the latest designs.");
            Save(next==null?Items.Where(x=>x!=old).ToArray():Items.Select(x=>x==old?next:x).ToArray(),old.Name,next?.Name);
        }
        internal void Save(Entry[] items,string? from=null,string? to=null){
            var next=new Shelf(1,Guid.NewGuid(),items);
            Validate(next);
            Exists(Folder);
            Directory.CreateDirectory(Folder);
            // Two windows may browse independently. Never overwrite an edit
            // made by the other window while this one displayed its preview.
            using var gate=new FileStream(Path.Combine(Folder,"Writing.lock"),FileMode.CreateNew,
                FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
            var disk=new Library(app).Load();
            if(data.Stamp!=disk.data.Stamp)throw new IOException("Reopen My Cats to load changes from another window.");
            // Change name references under the library lock. If the library write
            // fails, put back the previous picks before letting another editor in.
            var plan=from==to?null:RotationPlan.Load(app);
            var updated=plan?.OnLibraryChange(from,to);
            bool changed=!ReferenceEquals(updated,plan);
            if(changed)updated!.Save(app);
            try{Atomic(FileName,next,MaxLibrary,data.Stamp!=Guid.Empty);}
            catch{
                if(changed)plan!.Save(app);
                throw;
            }
            data=next;
            ReloadRotation=changed&&plan!.Mode!=RotationMode.Off;
        }
    }
    internal static void Migrate(string oldApp,string newApp){
        var source=new Library(oldApp).Load();
        if(source.Missing)return;
        var target=new Library(newApp);
        target.Save(source.Items);
        var copy=new Library(newApp).Load();
        var latest=new Library(oldApp).Load();
        if(!JsonSerializer.SerializeToUtf8Bytes(copy.Items).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(latest.Items)))
            throw new IOException("Check My Cats for changes and retry the update.");
    }
}
