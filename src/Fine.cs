using static System.Math;

// The authored key remains available for gestures, debug and wake transitions.
// Pixel caching and presentation use the exact, higher-density rig sample.
internal sealed class FineBank(CoatSource coat,StoredPose? anchor=null) : IDisposable
{
    internal readonly bool StoresLand=File.Exists(Path.Combine(AppContext.BaseDirectory,(Coats.Tabby(coat.Id)?"Orange":"")+"Land0.frames"));
    internal const int Start=Atlas.Total+64*28+32*24, Dream=Start,
        Walk=Dream+32*948, Land=Walk+64*168, Tail=Land+32*384, Sit=Tail+32*576, End=Sit+32*576,
        Total=End-Start;
    readonly IdleFile?[] banks=new IdleFile?[40];
    byte[]? scratch;
    IdleFile? current;
    readonly string prefix=Coats.Tabby(coat.Id)?"Orange":"";
    readonly sbyte[] storedBreathing=new sbyte[8];
    internal bool StoredBreathing(int heading){
        int part=heading/4;
        ref sbyte value=ref storedBreathing[part];
        if(value==0)value=File.Exists(Path.Combine(AppContext.BaseDirectory,prefix+"Breathe"+part+".frames"))?(sbyte)1:(sbyte)-1;
        return value==1;
    }
    internal void Draw(int key,int previous,Span<uint> pixels,out int dx,out int dy,out Rectangle box){
        (int slot,int first,int size,string name)=key switch{
            <Walk=>(0,Dream,32*948,"Dream"),
            <Land=>(1,Walk,64*168,"Tiptoe"),
            <Tail=>(2,Land,32*384,"Land"),
            <Sit=>(3,Tail,32*576,"Breathe"),
            _=>(4,Sit,32*576,"Sit")
        };
        int partSize=size/8,part=(key-first)/partSize;
        first+=part*partSize;
        var file=banks[slot*8+part]??=new IdleFile(prefix+name+part,coat,partSize,scratch??=new byte[131072],anchor);
        if(current!=file){file.Invalidate();current=file;}
        file.Expand(key-first,pixels,out dx,out dy,previous-first);
        box=file.Bounds;
    }
    public void Dispose(){foreach(var file in banks)file?.Dispose();}
}

internal sealed partial class Renderer
{
    internal int VisualKey {get;private set;}=-1;
    internal int MotionHz=144;
    internal float FractionX,FractionY;
    int fine;
    int DreamKey(int i)=>FineBank.Dream+Heading32*948+i;
    // The overlay uses the display clock for visible rig motion. Once fully
    // faded, preserve the existing event-only sleep. No spin loop or polling.
    void Detail(int key){
        fine=key;
        NextWakeSeconds=1.0/Max(1,MotionHz);
    }
    static int PhaseSample(double t,int last)=>Clamp((int)Round(t*last),0,last);
}
