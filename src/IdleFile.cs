// Keep the same logical addresses for stored, partially stored and procedural poses.
// Each FineBank part owns a decoder. Only that part's local indexes go to disk.
internal sealed class IdleFile:IDisposable {
    readonly CoatSource source;
    readonly Inverse? walk;
    NativeSteps? stored;
    string? partialName;
    int firstStored;
    internal static bool Unavailable(Exception error)=>error is IOException or InvalidDataException or UnauthorizedAccessException;
    readonly int bank,offset,size;
    internal int Hits,Misses;
    internal Rectangle Bounds {get;private set;}
    internal IdleFile(string name,CoatSource coat,int count=32*312,byte[]? workspace=null,StoredPose? anchor=null){
        size=count;
        source=coat;
        string id=name.StartsWith("Orange",StringComparison.Ordinal)?name[6..]:name;
        if(char.IsAsciiDigit(id[^1])){offset=(id[^1]-'0')*count;id=id[..^1];}
        bank=id switch{"Dream"=>0,"Tiptoe"=>1,"Land"=>2,"Breathe"=>3,"Sit"=>4,"Idle"=>8,"Read"=>12,_=>throw new InvalidDataException(name)};
        if((name is "OrangeIdle" or "OrangeRead")&&HasFile(name)){
            partialName=name;firstStored=bank==12?184:240;
        }
        if(bank==1&&HasFile(name))walk=new Inverse(name,coat,count,workspace,anchor:anchor);
        else if(bank is 0 or 2 or 3 or 4 && HasFile(name)){
            try{stored=new NativeSteps(name,coat,count,workspace);}
            catch(Exception e)when(Unavailable(e)){System.Diagnostics.Trace.WriteLine(e);}
        }
    }
    internal void PrepareStored(){
        if(partialName==null||stored!=null)return;
        try{stored=new NativeSteps(partialName,source,size);}
        catch(Exception e)when(Unavailable(e)){
            // Leave the lazy retry and normal fallback intact.
            System.Diagnostics.Trace.WriteLine(e);
        }
    }
    static bool HasFile(string name)=>File.Exists(Path.Combine(AppContext.BaseDirectory,name+".frames"));
    internal void Expand(int key,Span<uint> dst,out int x,out int y,int previous=-1){
        if((uint)key>=size)throw new ArgumentOutOfRangeException(nameof(key));
        try{
            if(partialName!=null&&key%312>=firstStored)stored??=new NativeSteps(partialName,source,size);
            if(stored!=null&&(partialName==null||key%312>=firstStored)){
                stored.Expand(key,dst,out x,out y,previous);
                Bounds=stored.Bounds;Hits=stored.Hits;Misses=stored.Misses;return;
            }
        }catch(Exception e)when(Unavailable(e)){
            // Replace a partially decoded buffer with the same complete pose.
            System.Diagnostics.Trace.WriteLine(e);
            stored?.Dispose();stored=null;partialName=null;
        }
        if(walk!=null){
            walk.Expand(key,dst,out x,out y,previous);
            Bounds=walk.Bounds;Hits=walk.Hits;Misses=walk.Misses;return;
        }
        int before=DrawWorker.Hits;
        DrawWorker.Get(bank,offset+key,source,dst,out x,out y,out var box);Bounds=box;
        if(DrawWorker.Hits!=before)Hits++;else Misses++;
    }
    internal void Invalidate(){walk?.Invalidate();stored?.Invalidate();}
    public void Dispose(){walk?.Dispose();stored?.Dispose();}
}
