using System.Runtime.InteropServices;

// Invoked only from the explicit tray checkbox. Never saves preferences to the registry.
internal sealed class OptionalDot : IDisposable
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint LoadImageW(nint inst,string file,uint type,int width,int height,uint flags);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool SetSystemCursor(nint cursor,uint role);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool SystemParametersInfoW(uint action,uint param,nint data,uint options);
    internal const int Default=0xff5132,Read=27,Set=28;
    internal int Rgb{get;private set;}=Default;
    internal DotLook Look{get;private set;}
    static string Source=>Path.Combine(AppContext.BaseDirectory,"Coral-Dot.cur");
    [DllImport("user32.dll")]static extern bool DestroyCursor(nint h);
    internal bool Recolor(int rgb)=>Choose(rgb,Look);
    internal bool Choose(int rgb,DotLook look){
        if((uint)rgb>0xffffff||!look.Valid)return false;
        if(rgb==Rgb&&Look==look)return true;
        if(Active&&!Apply(rgb,look))return false;
        Rgb=rgb;Look=look;return true;
    }
    // Recolor only the coral-to-white coverage ramp. Leave the original
    // black outline, AND mask, DPI directory and hotspot bytes intact.
    static void Tint(byte[] data,int rgb){
        if(data.Length!=204702||BitConverter.ToInt32(data)!=0x20000||BitConverter.ToUInt16(data,4)!=9)throw new InvalidDataException();
        for(int k=0;k<9;k++){
            int e=6+16*k,w=data[e],start=BitConverter.ToInt32(data,e+12);
            if(w!=data[e+1]||w<32||w>128||start<150||start>data.Length-40-4*w*w||
                BitConverter.ToInt32(data,start)!=40||BitConverter.ToInt16(data,start+14)!=32)throw new InvalidDataException();
            for(int j=start+40,end=j+w*w*4;j<end;j+=4){
                if(data[j+3]!=255||data[j+2]!=255||data[j]>=255||data[j]<50)continue;
                int weight=255-data[j];
                for(int c=0;c<3;c++)data[j+c]=(byte)(255-((255-((rgb>>(8*c))&255))*weight+102)/205);
            }
        }
    }
    static nint Load(int rgb,DotLook look=default){
        if(rgb==Default&&look.Classic)return LoadImageW(0,Source,2,0,0,0x50);
        var data=File.ReadAllBytes(Source);
        if(look.Classic)Tint(data,rgb);else look.Paint(data,rgb);
        var path=Path.Combine(Path.GetTempPath(),"CatCursor-"+Guid.NewGuid().ToString("N")+".cur");
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read)){
            try{file.Write(data);file.Flush();}
            catch{file.Close();File.Delete(path);throw;}
        }
        try{return LoadImageW(0,path,2,0,0,0x50);}
        finally{try{File.Delete(path);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}}
    }
    // A dialog-only cursor is never passed to SetSystemCursor. The WinForms wrapper
    // borrows this native handle, so destroy it when the preview releases it.
    internal sealed class SampleCursor:IDisposable {
        nint handle;
        internal Cursor Pointer{get;}
        internal SampleCursor(int rgb,DotLook look){
            handle=Load(rgb,look);
            if(handle==0)throw new System.ComponentModel.Win32Exception();
            try{Pointer=new Cursor(handle);}catch{DestroyCursor(handle);throw;}
        }
        public void Dispose(){
            var h=Interlocked.Exchange(ref handle,0);if(h==0)return;
            Pointer.Dispose();DestroyCursor(h);
        }
    }
    static bool Apply(int rgb,DotLook look){
        try{
            nint cursor=Load(rgb,look);
            return cursor!=0&&SetSystemCursor(cursor,32512);
        }catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException){return false;}
    }
    internal static int Check(){
        var original=File.ReadAllBytes(Source);
        foreach(int rgb in new[]{Default,0,0xffffff,0x00bfde,0x8412ef}){
            var data=(byte[])original.Clone();Tint(data,rgb);
            if(!data.AsSpan(0,150).SequenceEqual(original.AsSpan(0,150)))throw new Exception("Directory changed");
            for(int k=0;k<9;k++){
                int e=6+k*16,w=data[e],at=BitConverter.ToInt32(data,e+12)+40;
                int x=BitConverter.ToUInt16(data,e+4),y=BitConverter.ToUInt16(data,e+6);
                if((BitConverter.ToInt32(data,at+4*((w-1-y)*w+x))&0xffffff)!=rgb)throw new Exception("Dot center");
                for(int i=at;i<at+4*w*w;i+=4)if(original[i+3]!=data[i+3]||original[i+2]!=255&&BitConverter.ToInt32(data,i)!=BitConverter.ToInt32(original,i))throw new Exception("Alpha or outline changed");
            }
            nint cursor=Load(rgb);if(cursor==0||!DestroyCursor(cursor))throw new Exception("Windows cursor load");
            var prefs=new Preferences(DotColor:rgb);
            if(System.Text.Json.JsonSerializer.Deserialize<Preferences>(System.Text.Json.JsonSerializer.Serialize(prefs))?.DotColor!=rgb)throw new Exception("Color save");
        }
        ClickPulse.Test();
        for(int shape=0;shape<DotLook.ShapeCount;shape++)for(int outline=0;outline<5;outline++)foreach(int size in new[]{4,7,20}){
            var look=DotLook.Create(shape,outline,size,0x6633cc,true);
            if(System.Text.Json.JsonSerializer.Deserialize<Preferences>(System.Text.Json.JsonSerializer.Serialize(new Preferences(DotAppearance:look.Packed)))?.DotAppearance!=look.Packed)throw new Exception("Pointer preference round trip");
            if(!look.Valid||look.Shape!=shape||look.Outline!=outline||look.Diameter!=size||look.OutlineColor!=0x6633cc||!look.Pulse)throw new Exception("Pointer style");
            var data=(byte[])original.Clone();
            look.Paint(data,0xff5132);
            if(!data.AsSpan(0,150).SequenceEqual(original.AsSpan(0,150)))throw new Exception("Cursor directory or hotspot changed");
            for(int k=0;k<9;k++){
                int e=6+k*16,w=data[e],start=BitConverter.ToInt32(data,e+12)+40,mask=start+w*w*4;
                int center=BitConverter.ToInt32(data,start+4*((w/2-1)*w+w/2));
                if((shape==1)!=(center==0))throw new Exception("Native cursor center");
                bool painted=false,custom=false;
                for(int y=0;y<w;y++)for(int x=0;x<w;x++){
                    int c=BitConverter.ToInt32(data,start+4*(y*w+x));
                    bool transparent=(data[mask+y*((w+31)/32*4)+x/8]&(128>>(x&7)))!=0;
                    if(transparent!=(c==0))throw new Exception("Mask mismatch");
                    if(c==0)continue;
                    painted=true;custom|=(c&0xffffff)==0x6633cc;
                    if(outline==1&&(c&0xffffff)!=Default)throw new Exception("Unexpected outline");
                    if(x==0||x==w-1||y==0||y==w-1)throw new Exception("Clipped pointer");
                }
                if(!painted||outline==4&&!custom)throw new Exception("Missing paint");
            }
            nint ptr=Load(0x42bace,look);
            if(ptr==0||!DestroyCursor(ptr))throw new Exception("Cursor load failed");
        }
        if(new DotLook(-1).Valid||new DotLook(1L<<43).Valid||new DotLook((1L<<36)|7).Valid)throw new Exception("Bad style accepted");
        Console.WriteLine("180 shape, edge and size combinations at nine resolutions passed. Verified masks, hotspots, custom edges, native loads and pulse cleanup.");
        Console.WriteLine("Checked five colors at nine sizes, hotspot RGB, header, alpha, borders, preference round trips and native loads. No system cursor replaced.");return 0;
    }
    public bool Active{get;private set;}
    public bool TryChange(bool requested){
        if(requested==Active)return true;
        if(requested){
            if(!Apply(Rgb,Look))return false; // OCR_NORMAL. Windows consumes the handle.
        }else if(!SystemParametersInfoW(0x57,0,0,0))return false;
        Active=requested;
        return true;
    }
    public void Dispose(){
        if(Active&&!TryChange(false))
            MessageBox.Show("Windows could not reload the saved pointers. Reapply your saved scheme in Mouse Properties → Pointers.","Cat Cursor",MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
}
