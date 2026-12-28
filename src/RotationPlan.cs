using System.Text.Json.Serialization;

[JsonConverter(typeof(JsonStringEnumConverter<RotationMode>))]
internal enum RotationMode { Off, Random, Daily, Every30Minutes }

internal sealed record RotationChoice(Coat Skin,string? Name=null,Pattern? Design=null){
    internal bool Matches(Coat coat,string? name)=>Skin==coat&&StringComparer.OrdinalIgnoreCase.Equals(Name,name);
}

// Names are library keys only. Never turn a name from a rotation into a file path.
internal sealed record RotationPlan(int Format,RotationMode Mode,Coat[] BuiltIns,string[] Saved){
    internal const int Reload=47,Limit=4<<20;
    internal const string FileName="Rotation.json";
    internal static readonly RotationPlan Off=new(1,RotationMode.Off,[],[]);
    internal static RotationPlan? Load(string app)=>CatLibrary.ReadRotation(Path.Combine(app,FileName));
    internal void Save(string app,bool replace=true)=>CatLibrary.WriteRotation(Path.Combine(app,FileName),this,replace);
    internal static void Migrate(string old,string target)=>Load(old)?.Save(target,false);

    // A new design must never inherit a missing or deleted cat's rotation slot.
    internal RotationPlan OnLibraryChange(string? from,string? to){
        var names=new List<string>(Saved.Length);
        foreach(var name in Saved){
            if(StringComparer.OrdinalIgnoreCase.Equals(name,from)){
                if(to!=null)names.Add(to);
            }else if(!StringComparer.OrdinalIgnoreCase.Equals(name,to))names.Add(name);
        }
        if(names.SequenceEqual(Saved))return this;
        return this with{Saved=names.ToArray(),Mode=names.Count+BuiltIns.Length==0?RotationMode.Off:Mode};
    }
    internal RotationChoice[] Choices(string app,bool legacy=false){
        var pool=BuiltIns.Select(c=>new RotationChoice(c)).ToList();
        if(legacy||Saved.Length>0){
            var entries=CatLibrary.RotationEntries(app);
            if(legacy)pool.AddRange(entries.Where(i=>i.Star).Select(i=>i.Choice));
            else{
                var latest=entries.ToDictionary(i=>i.Choice.Name!,i=>i.Choice,StringComparer.OrdinalIgnoreCase);
                foreach(string name in Saved)if(latest.TryGetValue(name,out var item))pool.Add(item);
            }
        }
        return pool.ToArray();
    }
    internal bool Includes(RotationChoice choice)=>choice.Name!=null
        ?Saved.Contains(choice.Name,StringComparer.OrdinalIgnoreCase):BuiltIns.Contains(choice.Skin);
    internal int DelayMinutes(Random rng)=>Mode switch{
        RotationMode.Random=>rng.Next(20,91),RotationMode.Every30Minutes=>30,_=>0
    };
    internal RotationChoice? Choose(RotationChoice[] pool,Coat current,string? name,DateOnly date,Random rng){
        if(Mode==RotationMode.Off||pool.Length==0)return null;
        // Calendar indexing survives restarts and always advances on the next local date.
        if(Mode==RotationMode.Daily)return pool[date.DayNumber%pool.Length];
        int previous=Array.FindIndex(pool,x=>x.Matches(current,name));
        if(Mode==RotationMode.Every30Minutes||pool.Length==1)return pool[(previous+1)%pool.Length];
        int index=rng.Next(pool.Length-(previous<0?0:1));
        return pool[previous>=0&&index>=previous?index+1:index];
    }
}

internal static partial class CatLibrary {
    internal static (RotationChoice Choice,bool Star)[] RotationEntries(string app)=>
        new Library(app).Load().Items.Select(e=>(new RotationChoice(Coat.Custom,e.Name,e.Versions[0].Cat),e.Favorite)).ToArray();
    internal static RotationPlan? ReadRotation(string path){
        if(!Exists(path))return null;
        var plan=Read<RotationPlan>(path,RotationPlan.Limit);
        CheckRotation(plan);return plan;
    }
    static void CheckRotation(RotationPlan p){
        if(p.Format!=1||!Enum.IsDefined(p.Mode)||p.BuiltIns==null||p.Saved==null||
            p.BuiltIns.Length>Coats.All.Length||p.BuiltIns.Any(c=>!Coats.All.Contains(c))||
            p.BuiltIns.Distinct().Count()!=p.BuiltIns.Length||p.Saved.Any(n=>!ValidName(n))||
            p.Saved.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=p.Saved.Length||
            p.Mode!=RotationMode.Off&&p.BuiltIns.Length+p.Saved.Length==0)
            throw new InvalidDataException("Check the selected cats in Rotation.json.");
    }
    internal static void WriteRotation(string path,RotationPlan plan,bool replace){
        CheckRotation(plan);
        Atomic(path,plan,RotationPlan.Limit,Exists(path)&&replace);
    }
}
