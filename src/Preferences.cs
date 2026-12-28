using System.Text.Json;

internal sealed record Preferences(bool Orange=false,bool Scroll=true,bool Fade=true,int Hz=144,bool Shake=false,
    bool Reading=false,bool Busy=true,bool Reactive=true,bool Composition=true,bool Automatic=true,bool SyncDisplay=true,bool ExtendedStride=false,int Sampling=1,string? Skin=null,bool Surprises=true,int NormalSize=100,int MenuSize=58,int DotColor=OptionalDot.Default,PointerOptions Pointer=default,int Behavior=0,bool CycleFavorites=false,long DotAppearance=0)
{
    internal Coat ActiveCoat=>Coats.Resolve(Skin,Orange);
    static string Location=>Path.Combine(AppContext.BaseDirectory,"Appearance.json");
    public static Preferences Load(){
        if(File.Exists(Location)&&new FileInfo(Location).Length<4096){
            try{
                var p=JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(Location));
                if(p!=null){p=p with{DotAppearance=new DotLook(p.DotAppearance).Valid?p.DotAppearance:0,DotColor=(uint)p.DotColor<=0xffffff?p.DotColor:OptionalDot.Default,Sampling=Math.Clamp(p.Sampling,0,2),NormalSize=CursorSizes.Limit(p.NormalSize),MenuSize=CursorSizes.Limit(p.MenuSize)};return p.Hz is 60 or 72 or 120 or 144?p:p with{Hz=120};}
            }catch(Exception e)when(e is JsonException or IOException or UnauthorizedAccessException){}
        }
        return new();
    }
    internal void Save(){
        string temp=Location+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(this));
            File.Move(temp,Location,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

